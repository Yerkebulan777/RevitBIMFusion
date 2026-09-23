using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomHolePairResolver
{
    private static readonly double GridPriorityFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridPriorityMm);

    internal static List<DimLine> WithWallGaps(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        var stamped = new List<DimLine>(lines.Count);

        foreach (DimLine line in lines)
        {
            stamped.Add(line with { WallGapMm = RoomHoleGridReach.AxisGapMm(SpanOf(line), walls) });
        }

        return stamped;
    }

    // Targets собирает RoomBoundaryPipeline.Build один раз на прогон (с WallExtender).
    public static List<DimLine> Apply(IReadOnlyList<DimLine> lines, RoomHoleGridReach.HoleTargets targets)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<(int Left, int Right)> pairs = CollectGreedyPairs(lines);
        var winnerByIndex = new Dictionary<int, DimLine>(pairs.Count);
        var loserIndices = new HashSet<int>();

        // Победитель — DimLineScore. Ничья — обе линии победители, обе дотягиваются.
        foreach ((int left, int right) in pairs)
        {
            int compare = DimLineScore.Compare(lines[left].Score, lines[right].Score);
            Settle(left, compare >= 0);
            Settle(right, compare <= 0);
        }

        void Settle(int index, bool wins)
        {
            if (wins)
            {
                winnerByIndex[index] = ExtendWinner(lines[index], targets);
            }
            else
            {
                _ = loserIndices.Add(index);
            }
        }

        var result = new List<DimLine>(lines.Count - loserIndices.Count);

        for (int index = 0; index < lines.Count; index++)
        {
            if (loserIndices.Contains(index))
            {
                continue;
            }

            DimLine kept = winnerByIndex.TryGetValue(index, out DimLine? extended) ? extended : lines[index];
            result.Add(kept);
        }

        return result;
    }

    private static List<(int Left, int Right)> CollectGreedyPairs(IReadOnlyList<DimLine> lines)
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
            DimLine line = lines[index];
            double lengthFt = line.AlongMax - line.AlongMin;
            double lengthMm = UnitManager.FootToWholeMm(lengthFt);
            infoByIndex[index] = new HoleLineInfo(
                line.BoundaryElementIds,
                lengthMm,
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

                int orderedLeft = Math.Min(leftIndex, rightIndex);
                int orderedRight = Math.Max(leftIndex, rightIndex);
                _ = candidates.Add((perpGapMm, lenDiffMm, orderedLeft, orderedRight));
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

    private static bool IsPureRoomHole(DimLine line)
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
        DimLine left,
        DimLine right,
        HoleLineInfo leftInfo,
        HoleLineInfo rightInfo,
        out double perpGapMm,
        out double lenDiffMm)
    {
        perpGapMm = 0;
        lenDiffMm = 0;

        if (!leftInfo.ElementIds.Overlaps(rightInfo.ElementIds)
            || left.Perpendicular.DotProduct(right.Perpendicular) >= 0
            || !VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        DimLine longer = leftInfo.LengthMm >= rightInfo.LengthMm ? left : right;
        DimLine other = ReferenceEquals(longer, left) ? right : left;

        (_, _, double projectedPerp) = SegmentMergePredicate.ProjectInto(
            longer.Direction,
            longer.Perpendicular,
            other.Direction,
            other.Perpendicular,
            other.AlongMin,
            other.AlongMax,
            other.PerpOffset);

        double perpGapFt = Math.Abs(projectedPerp - longer.PerpOffset);
        perpGapMm = UnitManager.FootToWholeMm(perpGapFt);
        lenDiffMm = Math.Abs(leftInfo.LengthMm - rightInfo.LengthMm);

        return leftInfo.Dominant.Room.Id == rightInfo.Dominant.Room.Id
            || perpGapMm <= DimensionThresholds.FilterPairMaxPerpMm;
    }

    // Дотяг победителя — только AlongMin/AlongMax. Правило концов — RoomHoleGridReach.ResolveEnds.
    private static DimLine ExtendWinner(DimLine winner, RoomHoleGridReach.HoleTargets targets)
    {
        RoomLineCornerJoin.AxisSpan winnerSpan = SpanOf(winner);
        (RoomHoleGridReach.Reach minReach, RoomHoleGridReach.Reach maxReach) =
            RoomHoleGridReach.ResolveEnds(winnerSpan, targets, GridPriorityFt);

        return winner with
        {
            AlongMin = winner.AlongMin - minReach.Distance,
            AlongMax = winner.AlongMax + maxReach.Distance,
        };
    }

    private static RoomLineCornerJoin.AxisSpan SpanOf(DimLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
}
