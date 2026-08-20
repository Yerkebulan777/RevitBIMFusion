using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomHolePairResolver
{
    private static readonly double ParallelTolerance =
        Math.Sin(RoomLineAngleTolerance.Degrees * Math.PI / 180.0);
    private static readonly double GridPriorityFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);

    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> lines, View view, DimLog log)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<(int Left, int Right)> pairs = CollectGreedyPairs(lines);
        var winnerByIndex = new Dictionary<int, RoomLine>(pairs.Count);
        var loserIndices = new HashSet<int>();
        int extendedEnds = 0;
        int gridEnds = 0;

        if (pairs.Count > 0)
        {
            var targets = new RoomHoleGridReach.HoleTargets(
                RoomHoleTargetCollector.CollectGridAxes(view),
                RoomHoleTargetCollector.CollectThickWallAxes(view));

            foreach ((int left, int right) in pairs)
            {
                RoomLine leftLine = lines[left];
                RoomLine rightLine = lines[right];
                bool leftWins = CompareWinner(leftLine, rightLine, targets) <= 0;
                int winnerIndex = leftWins ? left : right;
                int loserIndex = leftWins ? right : left;

                (RoomLine extended, int ends, int grids) = ExtendWinner(
                    leftWins ? leftLine : rightLine, targets);
                winnerByIndex[winnerIndex] = extended;
                extendedEnds += ends;
                gridEnds += grids;
                _ = loserIndices.Add(loserIndex);
            }
        }

        var result = new List<RoomLine>(lines.Count - loserIndices.Count);

        for (int index = 0; index < lines.Count; index++)
        {
            if (loserIndices.Contains(index))
            {
                continue;
            }

            result.Add(winnerByIndex.TryGetValue(index, out RoomLine? extended) ? extended : lines[index]);
        }

        log.Logger?.LogDebug(
            "room-hole: {Pairs} pairs, {Hits} ends extended (grid {GridEnds}, wall {WallEnds}), {Dropped} culled",
            pairs.Count,
            extendedEnds,
            gridEnds,
            extendedEnds - gridEnds,
            loserIndices.Count);

        return result;
    }

    private static List<(int Left, int Right)> CollectGreedyPairs(IReadOnlyList<RoomLine> lines)
    {
        var holeIndices = new List<int>();

        for (int index = 0; index < lines.Count; index++)
        {
            if (IsPureRoomHole(lines[index]))
            {
                holeIndices.Add(index);
            }
        }

        // leftIndex не меняется по всему внутреннему rightPos-перебору ниже, а каждый rightIndex
        // повторяется на разных leftPos — ElementIds/длину (FootToWholeMm)/Dominant (сканирует
        // Segments) считаем один раз на индекс, а не на каждую пару.
        var infoByIndex = new Dictionary<int, HoleLineInfo>(holeIndices.Count);

        foreach (int index in holeIndices)
        {
            RoomLine line = lines[index];
            infoByIndex[index] = new HoleLineInfo(
                CollectElementIds(line),
                UnitManager.FootToWholeMm(line.AlongMax - line.AlongMin),
                line.Dominant);
        }

        var candidates = new SortedSet<(double PerpGapMm, double LenDiffMm, int Left, int Right)>();

        for (int leftPos = 0; leftPos < holeIndices.Count; leftPos++)
        {
            int leftIndex = holeIndices[leftPos];

            for (int rightPos = leftPos + 1; rightPos < holeIndices.Count; rightPos++)
            {
                int rightIndex = holeIndices[rightPos];

                if (!TryPair(
                        lines[leftIndex],
                        lines[rightIndex],
                        infoByIndex[leftIndex],
                        infoByIndex[rightIndex],
                        out double perpGapMm,
                        out double lenDiffMm))
                {
                    continue;
                }

                _ = candidates.Add((perpGapMm, lenDiffMm, Math.Min(leftIndex, rightIndex), Math.Max(leftIndex, rightIndex)));
            }
        }

        var used = new HashSet<int>();
        var pairs = new List<(int Left, int Right)>();

        foreach ((_, _, int left, int right) in candidates)
        {
            if (used.Contains(left) || used.Contains(right))
            {
                continue;
            }

            _ = used.Add(left);
            _ = used.Add(right);
            pairs.Add((left, right));
        }

        return pairs;
    }

    private static bool IsPureRoomHole(RoomLine line)
    {
        if (line.Weight != BoundaryWeight.RoomHole)
        {
            return false;
        }

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.Weight != BoundaryWeight.RoomHole)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct HoleLineInfo(HashSet<ElementId> ElementIds, double LengthMm, RoomBoundarySegment Dominant);

    private static bool TryPair(
        RoomLine left,
        RoomLine right,
        HoleLineInfo leftInfo,
        HoleLineInfo rightInfo,
        out double perpGapMm,
        out double lenDiffMm)
    {
        perpGapMm = 0;
        lenDiffMm = 0;

        if (!leftInfo.ElementIds.Overlaps(rightInfo.ElementIds)
            || left.Perpendicular.Dot(right.Perpendicular) >= 0
            || !SegmentMergePredicate.AreParallel(left.Direction, right.Direction, ParallelTolerance))
        {
            return false;
        }

        RoomLine longer = leftInfo.LengthMm >= rightInfo.LengthMm ? left : right;
        RoomLine other = ReferenceEquals(longer, left) ? right : left;

        (_, _, double projectedPerp) = SegmentMergePredicate.ProjectInto(
            longer.Direction,
            longer.Perpendicular,
            other.Direction,
            other.Perpendicular,
            other.AlongMin,
            other.AlongMax,
            other.PerpOffset);

        perpGapMm = UnitManager.FootToWholeMm(Math.Abs(projectedPerp - longer.PerpOffset));
        lenDiffMm = Math.Abs(leftInfo.LengthMm - rightInfo.LengthMm);

        return leftInfo.Dominant.Room.Id == rightInfo.Dominant.Room.Id
            || perpGapMm <= DimensionThresholds.RoomHolePairMaxPerpMm;
    }

    private static HashSet<ElementId> CollectElementIds(RoomLine line)
    {
        var ids = new HashSet<ElementId>();

        foreach (RoomBoundarySegment segment in line.Segments)
        {
            if (segment.BoundaryElementId != ElementId.InvalidElementId)
            {
                _ = ids.Add(segment.BoundaryElementId);
            }
        }

        return ids;
    }

    // Короче побеждает; при равной длине — ближе к Grid|стене (без порога приоритета); tie → UniqueId / ElementId.
    private static int CompareWinner(
        RoomLine left,
        RoomLine right,
        RoomHoleGridReach.HoleTargets targets)
    {
        double leftLengthMm = UnitManager.FootToWholeMm(left.AlongMax - left.AlongMin);
        double rightLengthMm = UnitManager.FootToWholeMm(right.AlongMax - right.AlongMin);
        int lengthCompare = leftLengthMm.CompareTo(rightLengthMm);

        if (lengthCompare != 0)
        {
            return lengthCompare;
        }

        double leftDistance = NearestTargetDistance(left, targets);
        double rightDistance = NearestTargetDistance(right, targets);
        int distanceCompare = leftDistance.CompareTo(rightDistance);

        if (distanceCompare != 0)
        {
            return distanceCompare;
        }

        int roomCompare = string.CompareOrdinal(left.Dominant.Room.UniqueId, right.Dominant.Room.UniqueId);

        return roomCompare != 0
            ? roomCompare
            : string.CompareOrdinal(
                left.Dominant.BoundaryElementId.ToString(),
                right.Dominant.BoundaryElementId.ToString());
    }

    private static double NearestTargetDistance(RoomLine line, RoomHoleGridReach.HoleTargets targets)
    {
        RoomLineCornerJoin.AxisSpan span = SpanOf(line);
        double? minReach = null;
        TakeCloser(RoomHoleGridReach.NearestHit(span, span.AlongMin, line.Direction.Negate(), targets.Grids), ref minReach);
        TakeCloser(RoomHoleGridReach.NearestHit(span, span.AlongMin, line.Direction.Negate(), targets.Walls), ref minReach);
        TakeCloser(RoomHoleGridReach.NearestHit(span, span.AlongMax, line.Direction, targets.Grids), ref minReach);
        TakeCloser(RoomHoleGridReach.NearestHit(span, span.AlongMax, line.Direction, targets.Walls), ref minReach);

        return minReach ?? double.PositiveInfinity;
    }

    private static void TakeCloser(double? candidate, ref double? minReach)
    {
        if (candidate is not null && (minReach is null || candidate < minReach))
        {
            minReach = candidate;
        }
    }

    // Дотяг победителя — только AlongMin/AlongMax, концы независимо. Перпендикулярная Grid уже
    // пересекает линию → концы не трогаем. Цель выбирает RoomHoleGridReach (Grid первична);
    // grid-счётчик — для сводки лога.
    private static (RoomLine Extended, int ExtendedEnds, int GridEnds) ExtendWinner(
        RoomLine winner,
        RoomHoleGridReach.HoleTargets targets)
    {
        RoomLineCornerJoin.AxisSpan span = SpanOf(winner);

        if (RoomHoleGridReach.CrossesPerpendicularGrid(span, targets))
        {
            return (winner, 0, 0);
        }

        RoomHoleGridReach.Reach minReach = RoomHoleGridReach.ResolveReach(
            span, span.AlongMin, winner.Direction.Negate(), targets, GridPriorityFt);
        RoomHoleGridReach.Reach maxReach = RoomHoleGridReach.ResolveReach(
            span, span.AlongMax, winner.Direction, targets, GridPriorityFt);

        return (winner with
        {
            AlongMin = winner.AlongMin - minReach.Distance,
            AlongMax = winner.AlongMax + maxReach.Distance,
        },
        (minReach.Distance > 0 ? 1 : 0) + (maxReach.Distance > 0 ? 1 : 0),
        (minReach.Target == RoomHoleGridReach.ReachTarget.Grid ? 1 : 0)
            + (maxReach.Target == RoomHoleGridReach.ReachTarget.Grid ? 1 : 0));
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(RoomLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
}
