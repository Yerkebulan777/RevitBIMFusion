using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Оси стен плана и запросы к ним: зазор до стены и до грани, стена между линиями, прижим, свои стены, ближайшая ось.
// Чистая геометрия; данные прогона (какие стены) — DimLineContext. Дотягивание концов — RoomLineReach.
internal static class PlanWallAxes
{
    // |DotProduct| < AlmostEqualTolerance.
    internal const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth, long HostId = 0);

    internal readonly record struct AxisHit(double Distance, long HostId);

    // Запасная граница для запаса текста: ящики стен по осям и полутолщине.
    // Исключение своих Id обязательно: грань своего ящика спереди на полутолщине —
    // ложный TextMargin = 0, линия стоит на этой стене. Чужие стены не исключаем никогда.
    internal static PairTextPacking.Segment[] PackingBoundary(IReadOnlyList<Axis> walls, HashSet<long> excludeIds)
    {
        var boundary = new List<PairTextPacking.Segment>(walls.Count * 4);
        foreach (Axis wall in walls)
        {
            if (excludeIds.Contains(wall.HostId))
            {
                continue;
            }

            XYZ end = wall.Start + wall.Direction * wall.Length;
            XYZ side = XYZ.BasisZ.CrossProduct(wall.Direction) * wall.HalfWidth;
            XYZ[] corners = [wall.Start + side, end + side, end - side, wall.Start - side];
            for (int i = 0; i < corners.Length; i++)
            {
                XYZ start = corners[i];
                XYZ next = corners[(i + 1) % corners.Length];
                boundary.Add(new(new(start.X, start.Y), new(next.X, next.Y)));
            }
        }

        return [.. boundary];
    }

    // Луч из точки на оси по перпендикуляру, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, minHalfWidth: null, padEnds: false)?.Distance;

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

    internal static bool WithinWallAxis(double perpDistance, double limitMm) =>
        UnitManager.FootToWholeMm(perpDistance) <= limitMm;

    internal static bool WithinWallAxis(double perpDistance) =>
        WithinWallAxis(perpDistance, DimensionThresholds.ParallelWallAxisMaxMm);

    // Сдвигаемая линия и параллельная стена вдоль её прежнего отрезка. Обе линии пары на месте — не проверяется.
    // От стены — можно, в том числе ниже пола при сохранении прежнего зазора. К стене: граница — ближайший прежний зазор пары с той же стороны > 0 (и на месте), но не больше порога.
    // Уже ближе порога — новая ось не ближе этого зазора; иначе не ближе порога. На оси стены prior не ослабляет порог.
    // Через ось стены сдвинутой линией — полный порог. Ровно порог и ровно прежний зазор не запрещают. null — ось можно.
    // hardMinMm — пол для нового отступа; прежний меньший положительный зазор с той же стороны его ослабляет.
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
            int boundMm = PairWallBoundMm(axis, frame, item, frameMoved, itemMoved, wallMin, wallMax, wallPerp, reachBound);
            // Прежний положительный зазор с той же стороны сохраняется даже ниже пола.
            if (boundMm == 0 && OverlapsAnyLine(frame, item, wallMin, wallMax))
            {
                boundMm = hardBound;
            }

            if (gapMm < boundMm)
            {
                blocking = new ParallelWallBlock(wall, gap, boundMm);
            }
        }

        return blocking;
    }

    // Факт для WallBetween между исходными осями: −1 — с любой стороны стены между осями вместе перекрывают линию вдоль больше WallBetweenMaxMm;
    // +1 — строго между осями нет ни одной параллельной стены; иначе 0. Расстояние до стены не важно.
    internal static double WallBetweenShare(RoomLineCornerJoin.AxisSpan first, RoomLineCornerJoin.AxisSpan second, IReadOnlyList<Axis> walls)
    {
        if (WallBetween(first, second, walls) is not null || WallBetween(second, first, walls) is not null)
        {
            return -1;
        }

        return WallsBetween(first, second, walls).Any() || WallsBetween(second, first, walls).Any() ? 0 : 1;
    }

    // Стены строго между осями, которые вместе перекрывают линию вдоль больше WallBetweenMaxMm (целые мм).
    // Линия на месте — null (между нет стен). Расстояние до стены не важно. Возвращает первую такую стену для лога.
    internal static Axis? WallBetween(RoomLineCornerJoin.AxisSpan axis, RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        List<(Axis Wall, double Min, double Max)> between = WallsBetween(axis, line, walls).ToList();
        if (UnitManager.FootToWholeMm(CoveredFt(line, between.Select(static w => (w.Min, w.Max)))) <= DimensionThresholds.WallBetweenMaxMm)
        {
            return null;
        }

        return between.Where(w => OverlapsAlong(line, w.Min, w.Max)).Select(static w => (Axis?)w.Wall).FirstOrDefault();
    }

    // Стены, чья ось строго между осями a и b (целые мм), с отрезком вдоль a.Direction.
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

    // Длина отрезка линии, покрытая стенами вдоль (объединение, без двойного счёта), в футах.
    private static double CoveredFt(RoomLineCornerJoin.AxisSpan line, IEnumerable<(double Min, double Max)> walls)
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

    // Стена перекрывает вдоль линию (больше 0 мм, как у пола). Направление у линий пары одно.
    internal static bool FacesLine(RoomLineCornerJoin.AxisSpan line, Axis wall)
    {
        (double wallMin, double wallMax) = WallAlong(line, wall);
        return OverlapsAlong(line, wallMin, wallMax);
    }

    // Стена перекрывает вдоль хотя бы одну линию пары — то же условие, что у пола.
    internal static bool FacesPair(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, Axis wall)
        => FacesLine(frame, wall) || FacesLine(item, wall);

    private static bool OverlapsAnyLine(RoomLineCornerJoin.AxisSpan frame, RoomLineCornerJoin.AxisSpan item, double wallMin, double wallMax)
        => OverlapsAlong(frame, wallMin, wallMax) || OverlapsAlong(item, wallMin, wallMax);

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

    // Предел локальной глубины до оси или грани; не зависит от рампы счёта.
    internal const int MeanGapCapMm = 5000;

    // Целые мм: минимум по пробам StationHits. Нет попадания — int.MaxValue.
    internal static int AxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double? nearest = null;
        foreach (double? hit in StationHits(line, walls))
        {
            if (hit < (nearest ?? double.PositiveInfinity))
            {
                nearest = hit;
            }
        }

        return nearest is double ft ? (int)UnitManager.FootToWholeMm(ft) : int.MaxValue;
    }

    // Средняя глубина до оси ближайшей стены, взвешенная по длине перекрытия.
    internal static int AxisMeanGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
        => CappedMeanDepthMm(line, walls, toFace: false);

    // Стыки равных частей около AlongProbeStepMm, концы не пробуются; пока частей не больше двух — середина. Луч — по нормали сдвига.
    private static double?[] StationHits(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        int stations = Math.Max(ProbePieces(line), 2);
        double pieceFt = line.Length / stations;
        var hits = new double?[stations - 1];
        for (int index = 1; index < stations; index++)
        {
            double along = line.AlongMin + (index * pieceFt);
            hits[index - 1] = NearestAxisHit(line, along, line.ShiftNormal, walls);
        }

        return hits;
    }

    private static int ProbePieces(RoomLineCornerJoin.AxisSpan line)
        => DimensionThresholds.FinishProbePieceCount(UnitManager.FootToMm(line.Length), DimensionThresholds.AlongProbeStepMm);

    // Подготовка осей/граней к общему расчёту глубины; среднее считается только в MeanDepthProfile.Measure.
    private static int CappedMeanDepthMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls, bool toFace)
    {
        if (line.Length <= 0)
        {
            return int.MaxValue;
        }

        List<MeanDepthProfile.Span> boundary = [];
        foreach (Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
            {
                continue;
            }

            XYZ end = wall.Start + wall.Direction * wall.Length;
            double u1 = wall.Start.DotProduct(line.Direction);
            double u2 = end.DotProduct(line.Direction);
            double v1 = wall.Start.DotProduct(line.ShiftNormal) - line.PerpOffset;
            double v2 = end.DotProduct(line.ShiftNormal) - line.PerpOffset;
            if (Math.Max(v1, v2) <= 0)
            {
                continue;
            }

            if (u1 > u2)
            {
                (u1, u2) = (u2, u1);
                (v1, v2) = (v2, v1);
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

            if (finish > start)
            {
                double halfWidth = toFace ? wall.HalfWidth : 0;
                double startDepth = v1 + slope * (start - u1) - halfWidth;
                double endDepth = v1 + slope * (finish - u1) - halfWidth;
                boundary.Add(new(start, finish, startDepth, endDepth));
            }
        }

        double limit = UnitManager.MmToFoot(MeanGapCapMm);
        var result = new MeanDepthProfile().Measure(boundary, line.AlongMin, line.AlongMax, limit);
        double meanMm = UnitManager.FootToMm(result.Depth);
        return double.IsPositiveInfinity(result.Depth) ? int.MaxValue : (int)Math.Round(meanMm, MidpointRounding.AwayFromZero);
    }

    // Средняя глубина до ближней грани (ось − полутолщина, не меньше 0), взвешенная по длине перекрытия.
    // Впереди стены нет — int.MaxValue (g = 1).
    internal static int FaceGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
        => CappedMeanDepthMm(line, walls, toFace: true);

    internal static AxisHit? NearestAlongRay(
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
}
