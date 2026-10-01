using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Дотягивание конца: расстояние до оси строго перпендикулярной цели.
// Стена не тоньше minHalfWidth (ровно порог берётся). В пределе wallMaxReach стена
// берётся всегда, даже если ось Grid ближе. Расстояние — до оси.
// Ось Grid — в пределе maxReach, конец на оси. Линии хватает одной привязки:
// одна стена гасит Grid другого конца, две стены остаются, без стены — ближайший Grid.
// Нет цели — расстояние 0.
// За ось стены pastWall добавляет вызывающий. Квадрат ElementId — на этом расстоянии, не на конце.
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

    private readonly record struct AxisHit(double Distance, long HostId);

    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line,
        HoleTargets targets,
        double minWallHalfWidth,
        double maxReach,
        double wallMaxReach)
    {
        Reach min = WallOrGridReach(
            line, line.AlongMin, line.Direction.Negate(), targets.Walls, targets.Grids, minWallHalfWidth, maxReach, wallMaxReach);
        Reach max = WallOrGridReach(
            line, line.AlongMax, line.Direction, targets.Walls, targets.Grids, minWallHalfWidth, maxReach, wallMaxReach);
        return KeepEnough(min, max);
    }

    private static (Reach Min, Reach Max) KeepEnough(Reach min, Reach max)
    {
        if (min.Target == ReachTarget.Wall || max.Target == ReachTarget.Wall)
        {
            return (
                min.Target == ReachTarget.Wall ? min : default,
                max.Target == ReachTarget.Wall ? max : default);
        }

        if (min.Target == ReachTarget.Grid && max.Target == ReachTarget.Grid)
        {
            return min.Distance > max.Distance ? (default, max) : (min, default);
        }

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
        double wallMaxReach)
    {
        AxisHit? wall = NearestAlongRay(line, along, rayDirection, walls, minHalfWidth, padEnds: true, includeOrigin: true);
        if (wall is { } hitWall && hitWall.Distance <= wallMaxReach)
        {
            return new Reach(hitWall.Distance, ReachTarget.Wall, hitWall.HostId);
        }

        AxisHit? grid = NearestAlongRay(line, along, rayDirection, grids, minHalfWidth: null, padEnds: true, includeOrigin: true);
        if (grid is { } hitGrid && hitGrid.Distance <= maxReach)
        {
            return new Reach(hitGrid.Distance, ReachTarget.Grid, hitGrid.HostId);
        }

        return new Reach(0, ReachTarget.None);
    }

    // Оба конца: сначала стены, потом оси Grid. Стена пишется раньше Grid.
    internal static void AppendEndHosts(
        XYZ minEnd,
        XYZ maxEnd,
        double halfSize,
        HoleTargets targets,
        double minWallHalfWidth,
        List<long> hosts)
    {
        foreach (Axis wall in targets.Walls)
        {
            if (wall.HalfWidth >= minWallHalfWidth)
            {
                TryAdd(wall);
            }
        }

        foreach (Axis grid in targets.Grids)
        {
            TryAdd(grid);
        }

        void TryAdd(Axis axis)
        {
            if (axis.HostId != 0
                && !hosts.Contains(axis.HostId)
                && (OverlapsSquare(axis, minEnd, halfSize) || OverlapsSquare(axis, maxEnd, halfSize)))
            {
                hosts.Add(axis.HostId);
            }
        }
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
        bool padEnds,
        bool includeOrigin = false)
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

    // Торцы удлинены на полутолщину: луч дотягивания ловит торец так же, и конец садится на эту ось.
    private static bool OverlapsSquare(Axis axis, XYZ squareCenter, double halfSize)
    {
        if (axis.Length <= 1e-9)
        {
            return false;
        }

        XYZ dir = axis.Direction;
        XYZ perp = new(-dir.Y, dir.X, 0);
        double halfAlong = (axis.Length * 0.5) + axis.HalfWidth;
        XYZ center = axis.Start + (dir * (axis.Length * 0.5));
        return !Separated(dir) && !Separated(perp) && !Separated(XYZ.BasisX) && !Separated(XYZ.BasisY);

        bool Separated(XYZ probe)
        {
            double wallRadius = (Math.Abs(probe.DotProduct(dir)) * halfAlong) + (Math.Abs(probe.DotProduct(perp)) * axis.HalfWidth);
            double squareRadius = (Math.Abs(probe.X) + Math.Abs(probe.Y)) * halfSize;
            double distance = Math.Abs(((center.X - squareCenter.X) * probe.X) + ((center.Y - squareCenter.Y) * probe.Y));
            return distance > wallRadius + squareRadius;
        }
    }
}
