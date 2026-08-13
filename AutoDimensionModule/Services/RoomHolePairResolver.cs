using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Text;

namespace AutoDimensionModule.Services;

internal static class RoomHolePairResolver
{
    private static readonly double ParallelTolerance =
        Math.Sin(RoomLineMergeOrdering.BucketDegrees * Math.PI / 180.0);
    private static readonly double ExtendMaxFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleExtendMaxMm);
    private static readonly double GridFlushFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomHoleGridFlushMm);
    private static readonly double MinWallWidthFt =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm);
    private const double ParallelEpsilon = 1e-9;

    public static List<RoomLine> Apply(IReadOnlyList<RoomLine> lines, View view, ILogger? logger = null)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        List<(int Left, int Right)> pairs = CollectGreedyPairs(lines);
        var winnerByIndex = new Dictionary<int, RoomLine>(pairs.Count);
        var loserIndices = new HashSet<int>();
        int extendedEnds = 0;

        if (pairs.Count > 0)
        {
            List<AxisTarget> grids = CollectGrids(view);
            List<AxisTarget> walls = CollectWalls(view);

            foreach ((int left, int right) in pairs)
            {
                RoomLine leftLine = lines[left];
                RoomLine rightLine = lines[right];
                bool leftWins = CompareWinner(leftLine, rightLine, grids, walls) <= 0;
                int winnerIndex = leftWins ? left : right;
                int loserIndex = leftWins ? right : left;
                RoomLine winner = leftWins ? leftLine : rightLine;

                winnerByIndex[winnerIndex] = ExtendWinner(winner, grids, walls, ref extendedEnds);
                _ = loserIndices.Add(loserIndex);
            }
        }

        var result = new List<RoomLine>(lines.Count - loserIndices.Count);
        var dropIds = new StringBuilder();

        for (int index = 0; index < lines.Count; index++)
        {
            if (loserIndices.Contains(index))
            {
                RoomLineLog.AppendLineIds(dropIds, lines[index]);
                continue;
            }

            result.Add(winnerByIndex.TryGetValue(index, out RoomLine? extended) ? extended : lines[index]);
        }

        logger?.LogDebug(
            "room-hole: пар {Pairs}, удлинено концов {Hits}, отсеяно {Dropped}",
            pairs.Count,
            extendedEnds,
            loserIndices.Count);
        RoomLineLog.LogIds(logger, "room-drop hole", loserIndices.Count, dropIds);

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

    // Короче побеждает; при равной длине — ближе к Grid|стене (без cap 3000); tie → UniqueId / ElementId.
    private static int CompareWinner(
        RoomLine left,
        RoomLine right,
        IReadOnlyList<AxisTarget> grids,
        IReadOnlyList<AxisTarget> walls)
    {
        double leftLengthMm = UnitManager.FootToWholeMm(left.AlongMax - left.AlongMin);
        double rightLengthMm = UnitManager.FootToWholeMm(right.AlongMax - right.AlongMin);
        int lengthCompare = leftLengthMm.CompareTo(rightLengthMm);

        if (lengthCompare != 0)
        {
            return lengthCompare;
        }

        double leftDistance = NearestTargetDistanceFt(left, grids, walls) ?? double.PositiveInfinity;
        double rightDistance = NearestTargetDistanceFt(right, grids, walls) ?? double.PositiveInfinity;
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

    private static double? NearestTargetDistanceFt(
        RoomLine line,
        IReadOnlyList<AxisTarget> grids,
        IReadOnlyList<AxisTarget> walls)
    {
        double? minReach = null;
        TakeCloser(NearestHit(line, line.AlongMin, line.Direction.Negate(), grids), ref minReach);
        TakeCloser(NearestHit(line, line.AlongMin, line.Direction.Negate(), walls), ref minReach);
        TakeCloser(NearestHit(line, line.AlongMax, line.Direction, grids), ref minReach);
        TakeCloser(NearestHit(line, line.AlongMax, line.Direction, walls), ref minReach);

        return minReach;
    }

    private static void TakeCloser(double? candidate, ref double? minReach)
    {
        if (candidate is not null && (minReach is null || candidate < minReach))
        {
            minReach = candidate;
        }
    }

    private static RoomLine ExtendWinner(
        RoomLine winner,
        IReadOnlyList<AxisTarget> grids,
        IReadOnlyList<AxisTarget> walls,
        ref int extendedEnds)
    {
        double minReach = ResolveReach(winner, winner.AlongMin, winner.Direction.Negate(), grids, walls);
        double maxReach = ResolveReach(winner, winner.AlongMax, winner.Direction, grids, walls);

        if (minReach > 0)
        {
            extendedEnds++;
        }

        if (maxReach > 0)
        {
            extendedEnds++;
        }

        return winner with
        {
            AlongMin = winner.AlongMin - minReach,
            AlongMax = winner.AlongMax + maxReach,
        };
    }

    private static double ResolveReach(
        RoomLine line,
        double along,
        TopologyPoint rayDirection,
        IReadOnlyList<AxisTarget> grids,
        IReadOnlyList<AxisTarget> walls)
    {
        double? nearestGrid = NearestHit(line, along, rayDirection, grids);
        double? nearestWall = NearestHit(line, along, rayDirection, walls);

        if (nearestGrid is not null && nearestGrid.Value <= GridFlushFt)
        {
            return nearestGrid.Value;
        }

        double? best = null;
        TakeCloser(nearestGrid is not null && nearestGrid.Value <= ExtendMaxFt ? nearestGrid : null, ref best);
        TakeCloser(nearestWall is not null && nearestWall.Value <= ExtendMaxFt ? nearestWall : null, ref best);

        return best ?? 0;
    }

    private static double? NearestHit(
        RoomLine line,
        double along,
        TopologyPoint rayDirection,
        IReadOnlyList<AxisTarget> targets)
    {
        TopologyPoint rayOrigin = (line.Direction * along) + (line.Perpendicular * line.PerpOffset);
        // rayDirection не меняется по targets — ToXyz (аллокация XYZ) считаем один раз, а не на каждую цель.
        XYZ rayDirectionXyz = TopologyXyz.ToXyz(rayDirection);
        double? nearest = null;

        foreach (AxisTarget target in targets)
        {
            if (!VectorHelper.IsPerpendicular(rayDirectionXyz, target.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                TopologyXyz.ToTopologyPoint(target.Start),
                TopologyXyz.ToTopologyPoint(target.Direction),
                target.Length,
                ParallelEpsilon);

            if (distance is null)
            {
                continue;
            }

            double faceDistance = Math.Max(0, distance.Value - target.HalfWidth);
            TakeCloser(faceDistance, ref nearest);
        }

        return nearest;
    }

    private static List<AxisTarget> CollectGrids(View view)
    {
        var grids = new List<AxisTarget>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Grids)
                     .WhereElementIsNotElementType())
        {
            if (element is Grid { Curve: Line axis } && AxisTarget.TryCreate(axis, halfWidth: 0, element.Id, out AxisTarget target))
            {
                grids.Add(target);
            }
        }

        return grids;
    }

    private static List<AxisTarget> CollectWalls(View view)
    {
        var walls = new List<AxisTarget>();

        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .OfCategory(BuiltInCategory.OST_Walls)
                     .WhereElementIsNotElementType())
        {
            if (element is not Wall wall
                || wall.WallType?.Kind == WallKind.Curtain
                || wall.Location is not LocationCurve { Curve: Line axis }
                || !view.IsElementVisibleInView(wall)
                || wall.Width < MinWallWidthFt
                || !AxisTarget.TryCreate(axis, wall.Width / 2.0, wall.Id, out AxisTarget target))
            {
                continue;
            }

            walls.Add(target);
        }

        return walls;
    }
}
