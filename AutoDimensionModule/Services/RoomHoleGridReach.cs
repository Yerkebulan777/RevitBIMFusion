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

    // Отступ периметра: ParallelWallAxisMaxMm от каждой записанной оси. Пустой список — стены нет, отступ не запрещён.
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

    // Среднее поперечное расстояние оси линии до своих параллельных стен, целые мм. Нет таких стен — null.
    // Перпендикулярные не читаются. Счёт DimLineScore (o).
    internal static int? MeanOwnWallMm(RoomLineCornerJoin.AxisSpan line, IEnumerable<Axis> ownWalls)
    {
        double sum = 0;
        int count = 0;
        foreach (Axis wall in ownWalls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
            {
                continue;
            }

            sum += Math.Abs(line.PerpOffset - wall.Start.DotProduct(line.ShiftNormal));
            count++;
        }

        return count == 0 ? null : (int)UnitManager.FootToWholeMm(sum / count);
    }

    internal static bool WithinWallAxis(double perpDistance, double limitMm) =>
        UnitManager.FootToWholeMm(perpDistance) <= limitMm;

    internal static bool WithinWallAxis(double perpDistance) =>
        WithinWallAxis(perpDistance, DimensionThresholds.ParallelWallAxisMaxMm);

    // Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе линии пары на месте — не проверяется.
    // От стены — можно (но не ближе жёсткого пола). К стене: граница — ближайший прежний зазор пары с той же стороны > 0 (и на месте), но не больше порога.
    // Уже ближе порога — новая ось не ближе этого зазора; иначе не ближе порога. На оси стены prior не ослабляет порог.
    // Через ось стены сдвинутой линией — полный порог. Ровно порог и ровно прежний зазор не запрещают. null — ось можно.
    // hardMinMm — жёсткий пол: стена перекрывает вдоль хоть одну линию пары — ось не ближе пола; прежний зазор и сторона сдвига его не ослабляют.
    // Обе линии на месте — пол, как и остальное, не проверяется.
    // BoundMm — нарушенная граница. frame и item — прежние отрезки в базисе axis. Сторона нормали на ответ не влияет.
    internal readonly record struct ParallelWallBlock(Axis Wall, double Gap, int BoundMm);

    internal static ParallelWallBlock? BlockingParallelWall(
        RoomLineCornerJoin.AxisSpan axis,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        IReadOnlyList<Axis> walls,
        double limitMm,
        double hardMinMm = 0)
    {
        bool frameMoved = Moved(axis, frame);
        bool itemMoved = Moved(axis, item);
        if (!frameMoved && !itemMoved)
        {
            return null;
        }

        int limitBound = (int)Math.Round(limitMm, MidpointRounding.AwayFromZero);
        int hardBound = (int)Math.Round(hardMinMm, MidpointRounding.AwayFromZero);
        int reachBound = Math.Max(limitBound, hardBound);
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
            if (gapMm >= reachBound || (blocking is not null && gap >= blocking.Value.Gap))
            {
                continue;
            }

            (double wallMin, double wallMax) = WallAlong(axis, wall);
            int boundMm = PairWallBoundMm(axis, frame, item, frameMoved, itemMoved, wallMin, wallMax, wallPerp, limitBound);
            if (OverlapsAlong(frame, wallMin, wallMax) || OverlapsAlong(item, wallMin, wallMax))
            {
                boundMm = Math.Max(boundMm, hardBound);
            }

            if (gapMm < boundMm)
            {
                blocking = new ParallelWallBlock(wall, gap, boundMm);
            }
        }

        return blocking;
    }

    // Ровно половина — не больше, с запасом на ошибку плавающей точки.
    private const double ShareEpsilon = 1e-9;

    // Стены строго между осью и прежним отрезком линии, которые вместе покрывают вдоль больше WallBetweenMaxShare её длины.
    // Линия на месте — null (между нет стен). Расстояние до стены не важно. Возвращает первую такую стену для лога.
    internal static Axis? WallBetween(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        List<(Axis Wall, double Min, double Max)> between = WallsBetween(axis, line, walls).ToList();
        if (between.Count == 0)
        {
            return null;
        }

        between.Sort(static (left, right) => left.Min.CompareTo(right.Min));
        double share = CoveredShare(line, between.ConvertAll(static w => (w.Min, w.Max)));
        return share > DimensionThresholds.WallBetweenMaxShare + ShareEpsilon
            ? between.First(w => OverlapsAlong(line, w.Min, w.Max)).Wall
            : null;
    }

    // Пара: стены строго между линиями, которые покрывают больше WallBetweenMaxShare одной из них (как доля для счёта). Первая такая стена — для лога.
    internal static Axis? PairWallBetween(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, IReadOnlyList<Axis> walls)
    {
        if (WallBetweenCoverage(frame, item, walls) <= DimensionThresholds.WallBetweenMaxShare + ShareEpsilon)
        {
            return null;
        }

        return WallsBetween(frame, item, walls)
            .Where(w => OverlapsAlong(frame, w.Min, w.Max) || OverlapsAlong(item, w.Min, w.Max))
            .Select(w => (Axis?)w.Wall)
            .FirstOrDefault();
    }

    // Стены, чья ось строго между осями a и b (целые мм), с отрезком вдоль a.Direction. Одно правило для WallBetween и WallBetweenCoverage.
    private static IEnumerable<(Axis Wall, double Min, double Max)> WallsBetween(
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
                (double min, double max) = WallAlong(a, wall);
                yield return (wall, min, max);
            }
        }
    }

    // Счёт пары: наибольшая доля отрезка одной из двух линий, которую перекрывают параллельные стены строго между их осями (целые мм).
    // Стены считаются вместе: перекрытые вдоль куски не складываются дважды. 1 — не перекрыт хотя бы целый мм остатка; 0 — стен между линиями нет.
    internal static double WallBetweenCoverage(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, IReadOnlyList<Axis> walls)
    {
        List<(double Min, double Max)>? between = null;
        foreach ((_, double min, double max) in WallsBetween(frame, item, walls))
        {
            (between ??= new List<(double Min, double Max)>()).Add((min, max));
        }

        if (between is null)
        {
            return 0;
        }

        between.Sort(static (left, right) => left.Min.CompareTo(right.Min));
        double framed = CoveredShare(frame, between);
        return framed >= 1 ? 1 : Math.Max(framed, CoveredShare(item, between));
    }

    // walls по возрастанию начала.
    private static double CoveredShare(RoomLineCornerJoin.AxisSpan line, List<(double Min, double Max)> walls)
    {
        double length = line.AlongMax - line.AlongMin;
        if (length <= 1e-9)
        {
            return 0;
        }

        double covered = 0;
        double reached = line.AlongMin;
        foreach ((double min, double max) in walls)
        {
            double start = Math.Max(Math.Max(min, line.AlongMin), reached);
            double end = Math.Min(max, line.AlongMax);
            if (end > start)
            {
                covered += end - start;
                reached = end;
            }
        }

        return UnitManager.FootToWholeMm(length - covered) <= 0 ? 1 : covered / length;
    }

    private static bool OverlapsAlong(RoomLineCornerJoin.AxisSpan line, double wallMin, double wallMax)
        => UnitManager.FootToWholeMm(Math.Min(wallMax, line.AlongMax) - Math.Max(wallMin, line.AlongMin)) > 0;

    // Стена перекрывает вдоль хотя бы одну линию пары — то же условие, что у пола. axis — ось, по которой берётся длина стены.
    internal static bool FacesPair(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, Axis wall)
    {
        (double wallMin, double wallMax) = WallAlong(axis, wall);
        return OverlapsAlong(frame, wallMin, wallMax) || OverlapsAlong(item, wallMin, wallMax);
    }

    private static bool Moved(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line)
        => UnitManager.FootToWholeMm(Math.Abs(axis.PerpOffset - line.PerpOffset)) > 0;

    // 0 — стена не перекрывает ни одну линию пары вдоль. Сдвинутая через ось стены — полный порог.
    // Иначе min(порог, ближайший прежний зазор пары с той же стороны > 0); линия на месте тоже задаёт зазор.
    // Prior 0 (на оси стены) порог не ослабляет. Ноль знака — не крест (уход с оси / посадка на ось).
    private static int PairWallBoundMm(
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

    // Отрезок оси стены вдоль line.Direction, концы по возрастанию.
    private static (double Min, double Max) WallAlong(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        double along0 = wall.Start.DotProduct(line.Direction);
        double along1 = along0 + (wall.Length * wall.Direction.DotProduct(line.Direction));
        return (Math.Min(along0, along1), Math.Max(along0, along1));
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

            (double wallMin, double wallMax) = WallAlong(line, wall);
            if (wallMax < line.AlongMin || wallMin > line.AlongMax)
            {
                continue;
            }

            bestGap = gap;
            bestPerp = perp;
        }

        return bestPerp;
    }

    // Целые мм: минимум по стыкам равных частей около AlongProbeStepMm.
    // Начало и конец не пробуются. Пока частей не больше двух — середина. Нет попадания — int.MaxValue.
    internal static int AxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double lengthFt = line.Length;
        int pieces = DimensionThresholds.FinishProbePieceCount(
            UnitManager.FootToMm(lengthFt),
            DimensionThresholds.AlongProbeStepMm);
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

    // Счёт DimLineScore: целые мм. Пробы в серединах равных частей около AlongProbeStepMm, лучи по нормали сдвига и против неё.
    // У каждой стороны — минимум по пробам до ближней грани стены (ось − полутолщина), не дальше MissingFaceGapMm; стены нет — MissingFaceGapMm.
    // Итог — среднее двух сторон.
    internal static int FaceGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double lengthFt = line.Length;
        int pieces = DimensionThresholds.FinishProbePieceCount(
            UnitManager.FootToMm(lengthFt),
            DimensionThresholds.AlongProbeStepMm);
        double pieceFt = lengthFt / pieces;
        double capMm = DimLineScore.MissingFaceGapMm;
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
