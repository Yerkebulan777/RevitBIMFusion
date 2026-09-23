using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Дотяг конца: расстояние до оси строго перпендикулярной цели.
// Ось Grid в пределах gridPriority побеждает даже ближнюю стену; дальше — только если ближе.
// Стена толще minHalfWidth. Ось, которая уже пересекает линию, держит ближний конец;
// концы на равном расстоянии не двигаются оба. Нет цели — расстояние openEnd.
// Чистая геометрия — файл в net8-тестах.
internal static class RoomHoleGridReach
{
    // «Строго перпендикулярна» лучу: |DotProduct| < SegmentMergePredicate.AlmostEqualTolerance.
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth);

    internal readonly record struct HoleTargets(IReadOnlyList<Axis> Grids, IReadOnlyList<Axis> Walls);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target);

    // Ось Grid внутри пролёта держит ближний конец. Середина — оба конца.
    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line,
        HoleTargets targets,
        double minWallHalfWidth,
        double gridPriority,
        double openEnd)
    {
        (bool freezeMin, bool freezeMax) = FrozenEnds(line, targets.Grids);
        XYZ minDirection = line.Direction.Negate();
        Reach min = freezeMin
            ? default
            : ResolveReach(line, line.AlongMin, minDirection, targets, minWallHalfWidth, gridPriority, openEnd);
        Reach max = freezeMax
            ? default
            : ResolveReach(line, line.AlongMax, line.Direction, targets, minWallHalfWidth, gridPriority, openEnd);
        return (min, max);
    }

    internal static Reach ResolveReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        HoleTargets targets,
        double minWallHalfWidth,
        double gridPriority,
        double openEnd)
    {
        double? nearestGrid = NearestGridReach(line, along, rayDirection, targets.Grids);
        if (nearestGrid is { } priorityDistance && priorityDistance <= gridPriority)
        {
            return new Reach(priorityDistance, ReachTarget.Grid);
        }

        double? nearestWall = NearestWallReach(line, along, rayDirection, targets.Walls, minWallHalfWidth);
        if (nearestGrid is { } gridDistance && (nearestWall is null || gridDistance < nearestWall))
        {
            return new Reach(gridDistance, ReachTarget.Grid);
        }

        return nearestWall is { } wallDistance
            ? new Reach(wallDistance, ReachTarget.Wall)
            : new Reach(openEnd, ReachTarget.None);
    }

    // Стена в пределах cap. Стены нет — ось Grid не дальше gridLimit. Иначе openEnd.
    // Стена дальше cap не заменяется осью и не получает openEnd.
    internal static double WallOrGridReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> walls,
        IReadOnlyList<Axis> grids,
        double minHalfWidth,
        double cap,
        double gridLimit,
        double openEnd)
    {
        double? wall = NearestWallReach(line, along, rayDirection, walls, minHalfWidth);
        if (wall is { } wallDistance)
        {
            return wallDistance <= cap ? wallDistance : 0;
        }

        double? grid = NearestGridReach(line, along, rayDirection, grids);
        return grid is { } gridDistance && gridDistance <= gridLimit ? gridDistance : openEnd;
    }

    // padEnds: отрезок оси расширен на полутолщину, конец на грани доходит до середины.
    internal static double? NearestWallReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> walls,
        double minHalfWidth)
        => NearestAlongRay(line, along, rayDirection, walls, minHalfWidth, padEnds: true);

    private static double? NearestGridReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> grids)
        => NearestAlongRay(line, along, rayDirection, grids, minHalfWidth: null, padEnds: true);

    // Луч из точки на оси по перпендикуляру, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, minHalfWidth: null, padEnds: false);

    // Целые мм: минимум по стыкам участков WallGapSampleStepMm. Начало и конец не пробуются.
    // Короче двух шагов — середина. Ни одна проба не попала в стену — int.MaxValue.
    internal static int AxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double lengthFt = line.AlongMax - line.AlongMin;
        double stepFt = UnitManager.MmToFoot(DimensionThresholds.WallGapSampleStepMm);
        double? nearest = null;

        if (lengthFt >= stepFt * 2)
        {
            for (double along = line.AlongMin + stepFt; along < line.AlongMax - ParallelEpsilon; along += stepFt)
            {
                double? hit = NearestAxisHit(line, along, line.Perpendicular, walls);
                if (hit is null || (nearest is not null && hit >= nearest))
                {
                    continue;
                }

                nearest = hit;
            }
        }
        else
        {
            double mid = (line.AlongMin + line.AlongMax) * 0.5;
            nearest = NearestAxisHit(line, mid, line.Perpendicular, walls);
        }

        return nearest is null ? int.MaxValue : (int)UnitManager.FootToWholeMm(nearest.Value);
    }

    private static (bool FreezeMin, bool FreezeMax) FrozenEnds(
        RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> grids)
    {
        bool freezeMin = false;
        bool freezeMax = false;
        double length = line.AlongMax - line.AlongMin;
        XYZ origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);

        foreach (Axis grid in grids)
        {
            double? hit = PlanarMath.RayHitDistance(
                origin, line.Direction, grid.Start, grid.Direction, grid.Length, ParallelEpsilon);
            if (hit is not { } distance
                || distance <= ParallelEpsilon
                || distance >= length - ParallelEpsilon)
            {
                continue;
            }

            double toMax = length - distance;
            if (Math.Abs(distance - toMax) <= ParallelEpsilon)
            {
                return (true, true);
            }

            if (distance < toMax)
            {
                freezeMin = true;
            }
            else
            {
                freezeMax = true;
            }
        }

        return (freezeMin, freezeMax);
    }

    private static double? NearestAlongRay(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> targets,
        double? minHalfWidth,
        bool padEnds)
    {
        XYZ rayOrigin = RoomLineCornerJoin.PointAt(line, along);
        double? nearest = null;

        foreach (Axis target in targets)
        {
            if (minHalfWidth is { } min && target.HalfWidth <= min)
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

            if (distance is null || (nearest is not null && distance >= nearest))
            {
                continue;
            }

            nearest = distance;
        }

        return nearest;
    }
}
