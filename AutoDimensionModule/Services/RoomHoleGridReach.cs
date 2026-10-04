using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// До оси строго перпендикулярной цели. Стена в пределе важнее Grid; ровно порог берётся.
// Одна стена гасит Grid другого конца. Квадрат ElementId — на оси цели, не на конце.
// Вложение попутных и выбор победителя: параллельные стены между линиями закрывают короткую.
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

    // Луч из точки на оси по перпендикуляру, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, minHalfWidth: null, padEnds: false)?.Distance;

    // Равная длина: закрытая стеной любая из двух. Иначе только короткая. Проекции уже в базисе второй линии.
    internal static bool BlocksNested(
        RoomLineCornerJoin.AxisSpan frame,
        double itemAlongMin,
        double itemAlongMax,
        double itemPerp,
        RoomLineCornerJoin.AxisSpan item,
        double frameAlongMin,
        double frameAlongMax,
        double framePerp,
        bool sameLength,
        IReadOnlyList<Axis> walls)
        => ShortIsPastParallelWall(frame, itemAlongMin, itemAlongMax, itemPerp, walls)
            || (sameLength && ShortIsPastParallelWall(item, frameAlongMin, frameAlongMax, framePerp, walls));

    // Вложение попутных и выбор победителя: параллельные стены между линиями вместе закрывают короткую.
    // Зазор между стенами и выступ торца — не больше CollinearGapMm. Ось стены ближе короткой.
    internal static bool ShortIsPastParallelWall(
        RoomLineCornerJoin.AxisSpan longer,
        double shortAlongMin,
        double shortAlongMax,
        double shortPerp,
        IReadOnlyList<Axis> walls)
    {
        double separation = shortPerp - longer.PerpOffset;
        double towardShort = separation < 0 ? -1.0 : 1.0;
        separation = Math.Abs(separation);

        int separationMm = (int)UnitManager.FootToWholeMm(separation);
        int shortLengthMm = (int)UnitManager.FootToWholeMm(shortAlongMax - shortAlongMin);
        if (separationMm <= 0 || shortLengthMm <= 0)
        {
            return false;
        }

        var covered = new List<(double Min, double Max)>();
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(longer.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double wallPerp = towardShort * (wall.Start.DotProduct(longer.ShiftNormal) - longer.PerpOffset);
            int wallGapMm = (int)UnitManager.FootToWholeMm(wallPerp);
            if (wallGapMm <= 0 || wallGapMm >= separationMm)
            {
                continue;
            }

            double alongStart = wall.Start.DotProduct(longer.Direction);
            double alongSpan = wall.Length * wall.Direction.DotProduct(longer.Direction);
            covered.Add((Math.Min(alongStart, alongStart + alongSpan), Math.Max(alongStart, alongStart + alongSpan)));
        }

        if (covered.Count == 0)
        {
            return false;
        }

        covered.Sort(static (left, right) => left.Min.CompareTo(right.Min));
        double slackMm = DimensionThresholds.CollinearGapMm;
        double runMin = covered[0].Min;
        double runMax = covered[0].Max;
        for (int index = 1; index < covered.Count; index++)
        {
            (double min, double max) = covered[index];
            if (UnitManager.FootToWholeMm(min - runMax) <= slackMm)
            {
                runMax = Math.Max(runMax, max);
                continue;
            }

            if (CoversShortLine(runMin, runMax, shortAlongMin, shortAlongMax, slackMm))
            {
                return true;
            }

            runMin = min;
            runMax = max;
        }

        return CoversShortLine(runMin, runMax, shortAlongMin, shortAlongMax, slackMm);
    }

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

    // Стена ближе порога запрещает ось, только если до сдвига она не была уже так близко.
    // До сдвига — меньший |Δperp| двух прежних осей. Он уже меньше порога, и новая ось не ближе него — можно.
    // BoundMm — этот зазор, иначе порог. Ровно порог и ровно прежний зазор не запрещают. null — ось можно.
    internal readonly record struct NestedWallBlock(Axis Wall, double Gap, int BoundMm);

    internal static NestedWallBlock? BlockingNestedWall(
        RoomLineCornerJoin.AxisSpan axis,
        double beforePerp,
        double otherPerp,
        IReadOnlyList<Axis> walls,
        double limitMm)
    {
        NestedWallBlock? blocking = null;
        int limitBound = (int)Math.Round(limitMm, MidpointRounding.AwayFromZero);
        foreach (Axis wall in walls)
        {
            if (NestedGap(axis, wall) is not double gap)
            {
                continue;
            }

            int gapMm = (int)UnitManager.FootToWholeMm(gap);
            if (gapMm >= limitMm)
            {
                continue;
            }

            int priorMm = Math.Min(WholePerpMm(axis, wall, beforePerp), WholePerpMm(axis, wall, otherPerp));
            int boundMm = priorMm < limitMm ? priorMm : limitBound;
            if (gapMm >= boundMm || (blocking is not null && gap >= blocking.Value.Gap))
            {
                continue;
            }

            blocking = new NestedWallBlock(wall, gap, boundMm);
        }

        return blocking;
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

    private static int WholePerpMm(RoomLineCornerJoin.AxisSpan axis, Axis wall, double perp)
        => (int)UnitManager.FootToWholeMm(Math.Abs(wall.Start.DotProduct(axis.ShiftNormal) - perp));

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
