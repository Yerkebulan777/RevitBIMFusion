using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Дотяг конца: расстояние до оси строго перпендикулярной цели.
// Стена не тоньше minHalfWidth (ровно порог берётся). В пределе maxReach побеждает
// более близкая из стены и оси Grid; на равном расстоянии — стена.
// Стена — до оси и ещё на её толщину. Ось Grid — до неё и ещё gridPast.
// Нет цели в пределе — расстояние 0, конец не двигается.
// HostId — ElementId цели. Нет цели — 0.
// Чистая геометрия — файл в net8-тестах.
internal static class RoomHoleGridReach
{
    // «Строго перпендикулярна» лучу: |DotProduct| < SegmentMergePredicate.AlmostEqualTolerance.
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth, long HostId = 0);

    internal readonly record struct HoleTargets(IReadOnlyList<Axis> Grids, IReadOnlyList<Axis> Walls);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target, long HostId = 0);

    private readonly record struct AxisHit(double Distance, double HalfWidth, long HostId);

    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line,
        HoleTargets targets,
        double minWallHalfWidth,
        double maxReach,
        double gridPast)
    {
        Reach min = WallOrGridReach(
            line, line.AlongMin, line.Direction.Negate(), targets.Walls, targets.Grids, minWallHalfWidth, maxReach, gridPast);
        Reach max = WallOrGridReach(
            line, line.AlongMax, line.Direction, targets.Walls, targets.Grids, minWallHalfWidth, maxReach, gridPast);
        return (min, max);
    }

    private static Reach WallOrGridReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> walls,
        IReadOnlyList<Axis> grids,
        double minHalfWidth,
        double maxReach,
        double gridPast)
    {
        AxisHit? wall = NearestAlongRay(line, along, rayDirection, walls, minHalfWidth, padEnds: true);
        AxisHit? grid = NearestAlongRay(line, along, rayDirection, grids, minHalfWidth: null, padEnds: true);
        if (wall is { } nearerWall && nearerWall.Distance <= maxReach
            && (grid is not { } competingGrid || competingGrid.Distance > maxReach || nearerWall.Distance <= competingGrid.Distance))
        {
            return new Reach(nearerWall.Distance + (nearerWall.HalfWidth * 2.0), ReachTarget.Wall, nearerWall.HostId);
        }

        if (grid is { } nearerGrid && nearerGrid.Distance <= maxReach)
        {
            return new Reach(nearerGrid.Distance + gridPast, ReachTarget.Grid, nearerGrid.HostId);
        }

        return default;
    }

    // Луч из точки на оси по перпендикуляру, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, minHalfWidth: null, padEnds: false)?.Distance;

    // Целые мм: минимум по стыкам равных частей около WallGapSampleStepMm.
    // Начало и конец не пробуются. Пока частей не больше двух — середина. Нет попадания — int.MaxValue.
    internal static int AxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double lengthFt = line.Length;
        int pieces = DimensionThresholds.FinishProbePieceCount(
            UnitManager.FootToMm(lengthFt),
            DimensionThresholds.WallGapSampleStepMm);
        int stations = Math.Max(pieces, 2);
        double pieceFt = lengthFt / stations;
        double? nearest = null;

        for (int index = 1; index < stations; index++)
        {
            double? hit = NearestAxisHit(line, line.AlongMin + (index * pieceFt), line.Perpendicular, walls);
            if (hit is null || (nearest is not null && hit >= nearest))
            {
                continue;
            }

            nearest = hit;
        }

        return nearest is null ? int.MaxValue : (int)UnitManager.FootToWholeMm(nearest.Value);
    }

    private static AxisHit? NearestAlongRay(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> targets,
        double? minHalfWidth,
        bool padEnds)
    {
        XYZ rayOrigin = RoomLineCornerJoin.PointAt(line, along);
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
                padEnds ? target.HalfWidth : 0);

            if (distance is null || (nearest is not null && distance >= nearest.Value.Distance))
            {
                continue;
            }

            nearest = new AxisHit(distance.Value, target.HalfWidth, target.HostId);
        }

        return nearest;
    }
}
