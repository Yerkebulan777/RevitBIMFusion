using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// До оси строго перпендикулярной цели. Стена в пределе важнее Grid; ровно порог берётся.
// Одна стена гасит Grid другого конца. Квадрат ElementId — на оси цели, не на конце.
internal static class RoomHoleGridReach
{
    // |DotProduct| < AlmostEqualTolerance.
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

    // Ось стены пересекает отрезок линии: перпендикулярна ей, не тоньше порога. Ровно порог берётся.
    // Торцы стены удлинены на полутолщину, как у луча дотягивания.
    internal static void AppendCrossingWallHosts(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<Axis> walls,
        double minWallHalfWidth,
        List<long> hosts)
    {
        XYZ origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        double length = line.Length;

        foreach (Axis wall in walls)
        {
            if (wall.HostId == 0 || wall.HalfWidth < minWallHalfWidth || hosts.Contains(wall.HostId))
            {
                continue;
            }

            if (!SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction))
            {
                continue;
            }

            if (PlanarMath.RayHitDistance(
                    origin,
                    line.Direction,
                    wall.Start,
                    wall.Direction,
                    wall.Length,
                    ParallelEpsilon,
                    wall.HalfWidth,
                    includeOrigin: true) is double distance
                && distance <= length)
            {
                hosts.Add(wall.HostId);
            }
        }
    }

    // Луч из точки на оси по перпендикуляру, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, minHalfWidth: null, padEnds: false)?.Distance;

    // Выступ каждого торца короткой ≤ slackMm. Ровно порог закрывает. Перекрытия нет — нет.
    internal static bool CoversShortLine(double wallMin, double wallMax, double shortAlongMin, double shortAlongMax, double slackMm)
    {
        double overlap = Math.Min(shortAlongMax, wallMax) - Math.Max(shortAlongMin, wallMin);
        return overlap > 0
            && UnitManager.FootToWholeMm(wallMin - shortAlongMin) <= slackMm
            && UnitManager.FootToWholeMm(shortAlongMax - wallMax) <= slackMm;
    }

    // Отступ и сдвиг периметра: ParallelWallAxisMm от каждой записанной оси. Пустой список — стены нет, сдвиг не запрещён.
    internal static bool WithinWallAxes(IReadOnlyList<double> axes, double newPerp)
        => axes.All(axis => WithinWallAxis(Math.Abs(newPerp - axis)));

    // Свои стены — стены BoundaryElementId линии. Держит каждая параллельная: новая ось не дальше limitMm от её оси.
    // Первая стена дальше порога и её поперечное расстояние до новой оси; null — все в пороге или параллельных нет.
    // Перпендикулярные не читаются.
    internal static (Axis Wall, double Gap)? FarOwnWall(IEnumerable<Axis> ownWalls, XYZ shiftNormal, double newPerp, double limitMm)
    {
        foreach (Axis wall in ownWalls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(shiftNormal, wall.Direction))
            {
                continue;
            }

            double gap = Math.Abs(newPerp - wall.Start.DotProduct(shiftNormal));
            if (!WithinWallAxis(gap, limitMm))
            {
                return (wall, gap);
            }
        }

        return null;
    }

    internal static bool WithinWallAxis(double perpDistance, double limitMm) =>
        UnitManager.FootToWholeMm(perpDistance) <= limitMm;

    internal static bool WithinWallAxis(double perpDistance) =>
        WithinWallAxis(perpDistance, DimensionThresholds.ParallelWallAxisMm);

    // Ближайшая по |Δperp| параллельная стена, вложенная в длину линии. Вложена — выступ каждого торца стены ≤ CollinearGapMm.
    internal static (Axis Wall, double Gap)? NearestNestedWall(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        (Axis Wall, double Gap)? nearest = null;
        foreach (Axis wall in walls)
        {
            if (NestedGap(line, wall) is not double gap || (nearest is not null && gap >= nearest.Value.Gap))
            {
                continue;
            }

            nearest = (wall, gap);
        }

        return nearest;
    }

    // Стена — любая параллельная, длина и сторона не важны. Проверяется каждая линия пары, которая сдвигается,
    // и только стены, которые перекрывают вдоль её прежний отрезок: новая ось не ближе порога к оси такой стены.
    // Линия уже стояла ближе порога с той же стороны — новая ось не ближе её прежнего зазора. Зазор другой линии не в счёт.
    // Перешла через ось стены — полный порог. Линия на месте не проверяется.
    // BoundMm — нарушенная граница. Ровно порог и ровно прежний зазор не запрещают. null — ось можно.
    // before и other — прежние отрезки в базисе axis.
    internal readonly record struct NestedWallBlock(Axis Wall, double Gap, int BoundMm);

    internal static NestedWallBlock? BlockingNestedWall(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan before,
        RoomLineCornerJoin.AxisSpan other,
        IReadOnlyList<Axis> walls,
        double limitMm)
    {
        NestedWallBlock? blocking = null;
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(axis.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double wallPerp = wall.Start.DotProduct(axis.ShiftNormal);
            double gap = Math.Abs(wallPerp - axis.PerpOffset);
            int gapMm = (int)UnitManager.FootToWholeMm(gap);
            if (gapMm >= limitMm || (blocking is not null && gap >= blocking.Value.Gap))
            {
                continue;
            }

            int boundMm = Math.Max(
                MovedLineBoundMm(axis, before, wall, wallPerp, limitMm),
                MovedLineBoundMm(axis, other, wall, wallPerp, limitMm));
            if (gapMm < boundMm)
            {
                blocking = new NestedWallBlock(wall, gap, boundMm);
            }
        }

        return blocking;
    }

    // 0 — линия не сдвигается или стена не перекрывает её отрезок вдоль.
    private static int MovedLineBoundMm(
        RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line, Axis wall, double wallPerp, double limitMm)
    {
        if (UnitManager.FootToWholeMm(Math.Abs(axis.PerpOffset - line.PerpOffset)) == 0 || !OverlapsAlong(line, wall))
        {
            return 0;
        }

        int limitBound = (int)Math.Round(limitMm, MidpointRounding.AwayFromZero);
        double priorOffset = line.PerpOffset - wallPerp;
        if (Math.Sign(priorOffset) != Math.Sign(axis.PerpOffset - wallPerp))
        {
            return limitBound;
        }

        return Math.Min((int)UnitManager.FootToWholeMm(Math.Abs(priorOffset)), limitBound);
    }

    // Общая часть вдоль — хотя бы целый мм.
    private static bool OverlapsAlong(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        double along0 = wall.Start.DotProduct(line.Direction);
        double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
        double overlap = Math.Min(Math.Max(along0, along1), line.AlongMax) - Math.Max(Math.Min(along0, along1), line.AlongMin);
        return UnitManager.FootToWholeMm(overlap) > 0;
    }

    // null — стена не параллельна или не вложена в длину линии.
    private static double? NestedGap(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
        {
            return null;
        }

        double along0 = wall.Start.DotProduct(line.Direction);
        double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
        if (!CoversShortLine(
            line.AlongMin,
            line.AlongMax,
            Math.Min(along0, along1),
            Math.Max(along0, along1),
            DimensionThresholds.CollinearGapMm))
        {
            return null;
        }

        return Math.Abs(wall.Start.DotProduct(line.ShiftNormal) - line.PerpOffset);
    }

    internal static double? NearestParallelAxisPerp(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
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

            double along0 = wall.Start.DotProduct(line.Direction);
            double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
            if (Math.Max(along0, along1) < line.AlongMin || Math.Min(along0, along1) > line.AlongMax)
            {
                continue;
            }

            bestGap = gap;
            bestPerp = perp;
        }

        return bestPerp;
    }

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
            double? hit = NearestAxisHit(line, line.AlongMin + (index * pieceFt), line.ShiftNormal, walls);
            if (hit is null || (nearest is not null && hit >= nearest))
            {
                continue;
            }

            nearest = hit;
        }

        return nearest is null ? int.MaxValue : (int)UnitManager.FootToWholeMm(nearest.Value);
    }

    // Счёт DimLineScore: целые мм. Пробы в серединах равных частей около WallGapSampleStepMm, лучи по нормали сдвига и против неё.
    // У каждой стороны — минимум по пробам до ближней грани стены (ось − полутолщина), не дальше MissingWallGapMm; стены нет — MissingWallGapMm.
    // Итог — среднее двух сторон.
    internal static int FaceGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double lengthFt = line.Length;
        int pieces = DimensionThresholds.FinishProbePieceCount(
            UnitManager.FootToMm(lengthFt),
            DimensionThresholds.WallGapSampleStepMm);
        double pieceFt = lengthFt / pieces;
        double capMm = DimLineScore.MissingWallGapMm;
        double frontMm = capMm;
        double backMm = capMm;

        for (int index = 0; index < pieces; index++)
        {
            double along = line.AlongMin + ((index + 0.5) * pieceFt);
            frontMm = Math.Min(frontMm, FaceMm(line, along, line.ShiftNormal, walls, capMm));
            backMm = Math.Min(backMm, FaceMm(line, along, line.ShiftNormal.Negate(), walls, capMm));
        }

        return (int)Math.Round((frontMm + backMm) / 2, MidpointRounding.AwayFromZero);
    }

    private static double FaceMm(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> walls, double capMm)
        => NearestFace(line, along, rayDirection, walls) is double ft ? Math.Min(UnitManager.FootToMm(ft), capMm) : capMm;

    // Ось ближе полутолщины — луч начался в стене, грань 0.
    private static double? NearestFace(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> walls)
    {
        XYZ rayOrigin = RoomLineCornerJoin.PointAt(line, along);
        double? nearest = null;

        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(rayDirection, wall.Direction))
            {
                continue;
            }

            if (PlanarMath.RayHitDistance(rayOrigin, rayDirection, wall.Start, wall.Direction, wall.Length, ParallelEpsilon) is not double distance)
            {
                continue;
            }

            double face = Math.Max(0, distance - wall.HalfWidth);
            if (nearest is null || face < nearest.Value)
            {
                nearest = face;
            }
        }

        return nearest;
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
