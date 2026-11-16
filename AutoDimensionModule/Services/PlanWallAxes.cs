using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PlanWallAxes
{
    internal const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth, long HostId = 0);

    internal readonly record struct AxisHit(double Distance, long HostId);


    internal static bool AreAllWallAxesWithinLimit(IReadOnlyList<double> axes, double newPerp)
        => axes.All(axis => IsWithinWallAxisLimit(Math.Abs(newPerp - axis)));

    internal static double CalculateWallGap(Axis wall, XYZ shiftNormal, double perpOffset)
        => Math.Abs(CalculateSignedWallGap(wall, shiftNormal, perpOffset));

    internal static double CalculateSignedWallGap(Axis wall, XYZ shiftNormal, double perpOffset)
    {
        if (SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction))
        {
            return wall.Start.DotProduct(shiftNormal) - perpOffset;
        }

        if (SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction))
        {
            double p1 = wall.Start.DotProduct(shiftNormal);
            double p2 = p1 + (wall.Direction.DotProduct(shiftNormal) * wall.Length);
            double min = Math.Min(p1, p2);
            double max = Math.Max(p1, p2);
            return perpOffset < min ? min - perpOffset : perpOffset > max ? max - perpOffset : 0;
        }

        return 0;
    }

    internal readonly record struct WallDistanceSummary(
        (Axis Wall, double Gap)? BeyondLimit,
        double MaxPos,
        Axis PosWall,
        double MaxNeg,
        Axis NegWall);

    internal static (Axis Wall, double Gap)? FindOwnWallBeyondLimit(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
        => InspectWallDistance(ownWalls, shiftNormal, newPerp, limitMm).BeyondLimit;

    internal static WallDistanceSummary InspectWallDistance(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
    {
        double maxPos = 0;
        double maxNeg = 0;
        Axis posWall = default;
        Axis negWall = default;
        foreach (Axis wall in ownWalls)
        {
            double signedGap = CalculateSignedWallGap(wall, shiftNormal, newPerp);
            double gap = Math.Abs(signedGap);
            if (gap > 0 && !IsWithinWallAxisLimit(gap, limitMm))
            {
                return new WallDistanceSummary((wall, gap), maxPos, posWall, maxNeg, negWall);
            }

            if (signedGap > ParallelEpsilon && signedGap > maxPos)
            {
                maxPos = signedGap;
                posWall = wall;
            }
            else if (-signedGap > ParallelEpsilon && -signedGap > maxNeg)
            {
                maxNeg = -signedGap;
                negWall = wall;
            }
        }

        double span = OppositeSpan(maxPos, maxNeg);
        (Axis Wall, double Gap)? spanViolation = span > 0 && !IsWithinWallAxisLimit(span, limitMm)
            ? (maxPos >= maxNeg ? posWall : negWall, span)
            : null;
        return new WallDistanceSummary(spanViolation, maxPos, posWall, maxNeg, negWall);
    }

    // Wall-to-wall span across the axis; 0 while all walls lie on one side.
    internal static double OppositeSpan(IEnumerable<Axis> walls, XYZ shiftNormal, double perpOffset)
    {
        double maxPos = 0;
        double maxNeg = 0;
        foreach (Axis wall in walls)
        {
            UpdateSideExtremes(CalculateSignedWallGap(wall, shiftNormal, perpOffset), ref maxPos, ref maxNeg);
        }

        return OppositeSpan(maxPos, maxNeg);
    }

    internal static double OppositeSpan(double maxPos, double maxNeg) => maxPos > 0 && maxNeg > 0 ? maxPos + maxNeg : 0;

    // Rejects only a span the added walls themselves widened past the limit; an already wide span is not blamed on them.
    internal static bool WidensSpanBeyondLimit(double spanBefore, double spanAfter, double limitMm)
        => spanAfter > spanBefore && !IsWithinWallAxisLimit(spanAfter, limitMm);

    internal static void UpdateSideExtremes(double signedGap, ref double maxPos, ref double maxNeg)
    {
        if (signedGap > ParallelEpsilon && signedGap > maxPos)
        {
            maxPos = signedGap;
        }
        else if (-signedGap > ParallelEpsilon && -signedGap > maxNeg)
        {
            maxNeg = -signedGap;
        }
    }

    internal static bool IsWithinWallAxisLimit(double perpDistance, double limitMm) =>
        UnitManager.FootToWholeMm(perpDistance) <= limitMm;

    internal static bool IsWithinWallAxisLimit(double perpDistance) =>
        IsWithinWallAxisLimit(perpDistance, DimensionThresholds.ParallelWallAxisMaxMm);

    internal readonly record struct ParallelWallBlock(Axis Wall, double Gap, int BoundMm);

    internal static ParallelWallBlock? FindBlockingParallelWall(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        IReadOnlyList<Axis> walls,
        double limitMm)
    {
        bool frameMoved = HasAxisMoved(axis, frame);
        bool itemMoved = HasAxisMoved(axis, item);
        if (!frameMoved && !itemMoved)
        {
            return null;
        }

        int limitBound = (int)Math.Round(limitMm, MidpointRounding.AwayFromZero);
        ParallelWallBlock? blocking = null;
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(axis.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double wallPerp = wall.Start.DotProduct(axis.ShiftNormal);
            double gap = Math.Abs(wallPerp - axis.PerpOffset);
            int gapMm = (int)UnitManager.FootToWholeMm(gap);
            if (gapMm >= limitBound || (blocking is not null && gap >= blocking.Value.Gap))
            {
                continue;
            }

            (double wallMin, double wallMax) = ProjectWallAlongLine(axis, wall);
            int boundMm = CalculatePairWallLimitMm(axis, frame, item, frameMoved, itemMoved, wallMin, wallMax, wallPerp, limitBound);
            if (boundMm == 0 && OverlapsAnyLine(frame, item, wallMin, wallMax))
            {
                boundMm = limitBound;
            }

            if (gapMm < boundMm)
            {
                blocking = new ParallelWallBlock(wall, gap, boundMm);
            }
        }

        return blocking;
    }

    internal readonly record struct WallCoverage(double Score, double CoveredFt, double LengthFt, IReadOnlyList<long> Ids)
    {
        internal string Describe() => "ids " + string.Join(",", Ids)
            + ", covered " + UnitManager.FootToWholeMm(CoveredFt) + "/" + UnitManager.FootToWholeMm(LengthFt) + " mm of the shorter";
    }

    internal static double CalculateWallSeparationScore(RoomLineCornerJoin.AxisSpan first, RoomLineCornerJoin.AxisSpan second, IReadOnlyList<Axis> walls)
        => MeasureWallsBetween(first, second, walls).Score;

    // Линейно: 1 без стен, 0 когда стены закрывают половину более короткой линии, -1 когда закрывают её целиком.
    // Считаются только стены в пределах длины этой линии: стена с тем же смещением в другом месте плана не «между».
    internal static WallCoverage MeasureWallsBetween(RoomLineCornerJoin.AxisSpan first, RoomLineCornerJoin.AxisSpan second, IReadOnlyList<Axis> walls)
    {
        double firstLength = first.AlongMax - first.AlongMin;
        double secondLength = second.AlongMax - second.AlongMin;
        if (Math.Abs(firstLength - secondLength) > 1e-9)
        {
            return firstLength < secondLength ? MeasureAgainstShorter(first, second, walls) : MeasureAgainstShorter(second, first, walls);
        }

        // Равные длины: порядок аргументов не должен менять оценку, берём худшую из двух.
        WallCoverage byFirst = MeasureAgainstShorter(first, second, walls);
        WallCoverage bySecond = MeasureAgainstShorter(second, first, walls);
        return bySecond.Score < byFirst.Score ? bySecond : byFirst;
    }

    private static WallCoverage MeasureAgainstShorter(RoomLineCornerJoin.AxisSpan shorter, RoomLineCornerJoin.AxisSpan other, IReadOnlyList<Axis> walls)
    {
        List<(Axis Wall, double Min, double Max)> between = [.. EnumerateWallsBetween(shorter, other, walls)
            .Where(w => OverlapsAlong(shorter, w.Min, w.Max))];
        double length = shorter.AlongMax - shorter.AlongMin;
        double covered = CalculateCoveredLength(shorter, between.Select(static w => (w.Min, w.Max)));
        double score = length > 0 ? Math.Max(-1, Math.Min(1, 1 - 2 * covered / length)) : 1;
        return new(score, covered, length, [.. between.Select(static w => w.Wall.HostId).Distinct()]);
    }

    private static IEnumerable<(Axis Wall, double Min, double Max)> EnumerateWallsBetween(
        RoomLineCornerJoin.AxisSpan a, RoomLineCornerJoin.AxisSpan b, IReadOnlyList<Axis> walls)
    {
        double lo = Math.Min(a.PerpOffset, b.PerpOffset);
        double hi = Math.Max(a.PerpOffset, b.PerpOffset);
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(a.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double wallPerp = wall.Start.DotProduct(a.ShiftNormal);
            if (UnitManager.FootToWholeMm(wallPerp - lo) > 0 && UnitManager.FootToWholeMm(hi - wallPerp) > 0)
            {
                (double min, double max) = ProjectWallAlongLine(a, wall);
                yield return (wall, min, max);
            }
        }
    }

    private static double CalculateCoveredLength(RoomLineCornerJoin.AxisSpan line, IEnumerable<(double Min, double Max)> walls)
    {
        double covered = 0;
        double reached = line.AlongMin;
        foreach ((double min, double max) in walls.OrderBy(static w => w.Min))
        {
            double start = Math.Max(Math.Max(min, line.AlongMin), reached);
            double end = Math.Min(max, line.AlongMax);
            if (end > start)
            {
                covered += end - start;
                reached = end;
            }
        }

        return covered;
    }

    private static bool OverlapsAlong(RoomLineCornerJoin.AxisSpan line, double wallMin, double wallMax)
        => UnitManager.FootToWholeMm(Math.Min(wallMax, line.AlongMax) - Math.Max(wallMin, line.AlongMin)) > 0;

    internal static bool FacesLine(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        (double wallMin, double wallMax) = ProjectWallAlongLine(line, wall);
        return OverlapsAlong(line, wallMin, wallMax);
    }

    internal static bool FacesPair(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, Axis wall)
        => FacesLine(frame, wall) || FacesLine(item, wall);

    private static bool OverlapsAnyLine(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, double wallMin, double wallMax)
        => OverlapsAlong(frame, wallMin, wallMax) || OverlapsAlong(item, wallMin, wallMax);

    private static bool HasAxisMoved(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line)
        => UnitManager.FootToWholeMm(Math.Abs(axis.PerpOffset - line.PerpOffset)) > 0;

    private static int CalculatePairWallLimitMm(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        bool frameMoved,
        bool itemMoved,
        double wallMin,
        double wallMax,
        double wallPerp,
        int limitBound)
    {
        int? closestPriorMm = null;
        for (int i = 0; i < 2; i++)
        {
            RoomLineCornerJoin.AxisSpan line = i == 0 ? frame : item;
            bool moved = i == 0 ? frameMoved : itemMoved;
            if (!OverlapsAlong(line, wallMin, wallMax))
            {
                continue;
            }

            double priorOffset = line.PerpOffset - wallPerp;
            double newOffset = axis.PerpOffset - wallPerp;
            int priorSign = Math.Sign(priorOffset);
            int newSign = Math.Sign(newOffset);
            if (priorSign != 0 && newSign != 0 && priorSign != newSign)
            {
                if (moved)
                {
                    return limitBound;
                }

                continue;
            }

            int priorMm = (int)UnitManager.FootToWholeMm(Math.Abs(priorOffset));
            if (priorMm == 0 || (closestPriorMm is int have && priorMm >= have))
            {
                continue;
            }

            closestPriorMm = priorMm;
        }

        return closestPriorMm is int prior ? Math.Min(prior, limitBound) : 0;
    }

    private static (double Min, double Max) ProjectWallAlongLine(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        double along0 = wall.Start.DotProduct(line.Direction);
        double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
        return (Math.Min(along0, along1), Math.Max(along0, along1));
    }

    internal static double? FindNearestParallelAxisOffset(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double? bestGap = null;
        double? bestPerp = null;
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double perp = wall.Start.DotProduct(line.ShiftNormal);
            double gap = Math.Abs(perp - line.PerpOffset);
            if (bestGap is not null && gap >= bestGap.Value)
            {
                continue;
            }

            (double wallMin, double wallMax) = ProjectWallAlongLine(line, wall);
            if (wallMax < line.AlongMin || wallMin > line.AlongMax)
            {
                continue;
            }

            bestGap = gap;
            bestPerp = perp;
        }

        return bestPerp;
    }

    private const int MeanGapCapMm = 10_000;

    internal static int MeasureMeanAxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
        => MeasureWallDepthMm(line, walls, crossWalls: false);

    // Score Gap and Proportion: non-parallel walls at any angle also count, by their axis and near end face.
    internal static int MeasureScoreGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> obstacles, IEnumerable<Axis>? extraObstacles = null)
        => MeasureWallDepthMm(line, obstacles, crossWalls: true, extraObstacles);

    internal static Axis ToAxis(DimLine line)
        => new(RoomLineCornerJoin.GetPointAt(line.Span, line.AlongMin), line.Direction, line.Length, 0);

    internal static bool HasObstacleAhead(RoomLineCornerJoin.AxisSpan line, Axis obstacle, bool crossWalls)
        => TryAppendDepthSegments(line, obstacle, crossWalls, boundary: null);

    internal static bool HasPlacementClearance(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines, double minClearanceMm = 1000)
    {
        foreach (Axis obstacle in ShiftObstacles(line, walls, dimensionLines))
        {
            if (!TryProjectAxis(line.Span, obstacle, out var projection))
            {
                continue;
            }

            (double u1, double u2, double v1, double v2) = projection;
            double start = Math.Max(line.AlongMin, u1);
            double finish = Math.Min(line.AlongMax, u2);
            if (finish <= start)
            {
                continue;
            }

            double slope = (v2 - v1) / (u2 - u1);
            double near = Math.Min(v1 + slope * (start - u1), v1 + slope * (finish - u1));
            double far = Math.Max(v1 + slope * (start - u1), v1 + slope * (finish - u1));
            if (far >= -1e-9 && near < UnitManager.MmToFoot(minClearanceMm) - 1e-9)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool HasMovementClearance(DimLine before, DimLine after, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines)
    {
        double shift = after.ProjectInto(before).PerpOffset - before.PerpOffset;
        if (Math.Abs(shift) < 1e-9)
        {
            return true;
        }
        DimLine toward = shift < 0 ? before with { ShiftNormal = before.ShiftNormal.Negate(), PerpOffset = -before.PerpOffset } : before;
        return HasPlacementClearance(toward, walls, dimensionLines);
    }

    internal static int MeasureShiftDepthMm(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines, double shiftMm = 0)
    {
        RoomLineCornerJoin.AxisSpan span = line.Span with { PerpOffset = line.PerpOffset + UnitManager.MmToFoot(shiftMm) };
        if (shiftMm < 0)
        {
            span = span.Reversed;
        }

        return MeasureWallDepthMm(span, walls, crossWalls: false, DimensionLineAxes(line, dimensionLines));
    }

    private static IEnumerable<Axis> ShiftObstacles(DimLine line, IReadOnlyList<Axis> walls, IReadOnlyList<DimLine> dimensionLines) =>
        walls.Concat(DimensionLineAxes(line, dimensionLines));

    private static IEnumerable<Axis> DimensionLineAxes(DimLine line, IReadOnlyList<DimLine> dimensionLines) =>
        dimensionLines
            .Where(other => !ReferenceEquals(line, other) && (line.TraceId <= 0 || line.TraceId != other.TraceId))
            .Select(ToAxis);

    private static bool TryProjectAxis(RoomLineCornerJoin.AxisSpan line, Axis wall, out (double U1, double U2, double V1, double V2) projection)
    {
        projection = default;
        return VectorHelper.IsParallel(line.Direction, wall.Direction)
            && TryProjectSegment(line, wall.Start, wall.Start + wall.Direction * wall.Length, out projection);
    }

    private static bool TryProjectSegment(RoomLineCornerJoin.AxisSpan line, XYZ a, XYZ b, out (double U1, double U2, double V1, double V2) projection)
    {
        double u1 = a.DotProduct(line.Direction);
        double u2 = b.DotProduct(line.Direction);
        double v1 = a.DotProduct(line.ShiftNormal) - line.PerpOffset;
        double v2 = b.DotProduct(line.ShiftNormal) - line.PerpOffset;
        projection = u1 <= u2 ? (u1, u2, v1, v2) : (u2, u1, v2, v1);
        return Math.Abs(u1 - u2) > 1e-9;
    }

    private static int MeasureWallDepthMm(RoomLineCornerJoin.AxisSpan line, IEnumerable<Axis> walls, bool crossWalls, IEnumerable<Axis>? extraObstacles = null)
    {
        if (line.Length <= 0)
        {
            return int.MaxValue;
        }

        List<MeanDepthProfile.Span> boundary = [];
        foreach (Axis wall in walls)
        {
            TryAppendDepthSegments(line, wall, crossWalls, boundary);
        }

        if (extraObstacles is not null)
        {
            foreach (Axis obstacle in extraObstacles)
            {
                TryAppendDepthSegments(line, obstacle, crossWalls, boundary);
            }
        }

        double limit = UnitManager.MmToFoot(MeanGapCapMm);
        double probeStep = UnitManager.MmToFoot(DimensionThresholds.AlongProbeStepMm);
        var result = MeanDepthProfile.MeasureMeanDepth(boundary, line.AlongMin, line.AlongMax, limit, probeStep);
        double depth = result.Depth;
        return double.IsPositiveInfinity(depth) ? int.MaxValue : (int)UnitManager.FootToWholeMm(depth);
    }

    // При boundary != null добавляет отрезки глубины; при boundary == null только проверяет наличие препятствия впереди.
    private static bool TryAppendDepthSegments(RoomLineCornerJoin.AxisSpan line, Axis wall, bool crossWalls, List<MeanDepthProfile.Span>? boundary)
    {
        bool parallel = VectorHelper.IsParallel(line.Direction, wall.Direction);
        if (!parallel && !crossWalls)
        {
            return false;
        }

        XYZ end = wall.Start + wall.Direction * wall.Length;
        if (TryClipDepthSegment(line, wall.Start, end, out MeanDepthProfile.Span axisSpan))
        {
            if (boundary is null)
            {
                return true;
            }

            boundary.Add(axisSpan);
        }

        // Any angle: the axis plus the near end face (its thickness); the far face hides behind the wall body.
        if (!parallel && wall.HalfWidth > 0)
        {
            XYZ near = wall.Start.DotProduct(line.ShiftNormal) <= end.DotProduct(line.ShiftNormal) ? wall.Start : end;
            XYZ side = new XYZ(-wall.Direction.Y, wall.Direction.X, 0) * wall.HalfWidth;
            if (TryClipDepthSegment(line, near - side, near + side, out MeanDepthProfile.Span endSpan))
            {
                if (boundary is null)
                {
                    return true;
                }

                boundary.Add(endSpan);
            }
        }

        return false;
    }

    // Keeps only the part in front of the line (v > ParallelEpsilon), so a wall that reaches the line rises from zero depth there.

    private static bool TryClipDepthSegment(RoomLineCornerJoin.AxisSpan line, XYZ a, XYZ b, out MeanDepthProfile.Span span)
    {
        span = default;
        if (!TryProjectSegment(line, a, b, out var projection))
        {
            return false;
        }

        (double u1, double u2, double v1, double v2) = projection;
        if (Math.Max(v1, v2) <= ParallelEpsilon)
        {
            return false;
        }

        double start = Math.Max(line.AlongMin, u1);
        double finish = Math.Min(line.AlongMax, u2);
        double slope = (v2 - v1) / (u2 - u1);
        if (v1 < 0 && v2 > 0)
        {
            start = Math.Max(start, u1 - v1 / slope);
        }
        else if (v2 < 0 && v1 > 0)
        {
            finish = Math.Min(finish, u1 - v1 / slope);
        }

        if (finish - start <= ParallelEpsilon)
        {
            return false;
        }

        span = new(start, finish, v1 + slope * (start - u1), v1 + slope * (finish - u1));
        return true;
    }

    internal static AxisHit? FindNearestAxisAlongRay(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> targets,
        double? minHalfWidth,
        bool padEnds,
        bool includeOrigin = false)
    {
        XYZ rayOrigin = RoomLineCornerJoin.GetPointAt(line, along);
        AxisHit? nearest = null;

        foreach (Axis target in targets)
        {
            if (minHalfWidth is { } min && target.HalfWidth < min)
            {
                continue;
            }

            if (!SegmentMergePredicate.ArePerpendicular(rayDirection, target.Direction))
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                target.Start,
                target.Direction,
                target.Length,
                ParallelEpsilon,
                padEnds ? target.HalfWidth : 0,
                includeOrigin);

            if (distance is null || (nearest is not null && distance >= nearest.Value.Distance))
            {
                continue;
            }

            nearest = new AxisHit(distance.Value, target.HostId);
        }

        return nearest;
    }
}
