namespace GeometryUtils;

/// <summary>
/// Строит стороны периметрального контура из осевых участков стен.
/// Пайплайн: ориентация → отсев interior spur → попарное сопряжение углов → рёбра.
/// </summary>
public static class WallContourRayCloser
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Собрать валидные стороны контура (оба угла найдены). Висящие участки в WallContourBuildResult.Edges не входят.
    /// segments — слитые коллинеарные осевые участки; maxExtension — допуск удлинения/обрезки до точки
    /// пересечения; naturalGap — продление ≤ порога считается natural в статистике; tolerance — допуск
    /// нулевой длины; minTurnSin — мин. |sin| угла между соседями, |sin| ≥ порога → поворот в [30°, 150°]
    /// при 0.5; maxParallelStubSin — max |sin| для отсечения короткого параллельного stub (тесселяция дуги);
    /// maxParallelStubPerp — max |Δperp| до более длинной почти параллельной оси.
    /// </summary>
    public static WallContourBuildResult Close(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double naturalGap,
        double tolerance,
        double minTurnSin,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count < 3)
        {
            return Failure("меньше трёх стеновых участков");
        }

        List<OrientedSegment> oriented = OrientSegments(segments, tolerance);

        if (oriented.Count < 3)
        {
            return Failure("меньше трёх ненулевых стеновых участков");
        }

        (List<OrientedSegment> withoutSpurs, List<WallContourDroppedInfo> spurDropped) =
            DropInteriorSpurs(oriented, naturalGap, maxExtension, minTurnSin);

        if (withoutSpurs.Count < 3)
        {
            return Failure(
                "меньше трёх стеновых участков после отсева interior spur",
                dropped: spurDropped);
        }

        CornerParams corners = ConjugateAllPairs(withoutSpurs, maxExtension, minTurnSin);
        corners = BridgeHangTips(withoutSpurs, corners, maxExtension, minTurnSin, naturalGap);
        EdgeBuildResult built = BuildEdges(
            withoutSpurs,
            corners,
            maxExtension,
            naturalGap,
            tolerance,
            minTurnSin,
            maxParallelStubSin,
            maxParallelStubPerp);

        (List<WallContourHangInfo> hangs, List<WallContourDroppedInfo> hangSpurs) =
            ReclassifyInteriorHangSpurs(built.Hangs, withoutSpurs, naturalGap, maxExtension, minTurnSin);

        List<WallContourDroppedInfo> allDropped = [.. spurDropped, .. built.Dropped, .. hangSpurs];

        if (built.Edges.Count == 0)
        {
            return Failure("после сопряжения не построено ни одной валидной стороны", hangs, allDropped);
        }

        bool closedRing = corners.CloseRing
            && hangs.Count == 0
            && built.Edges.Count == withoutSpurs.Count;

        if (closedRing)
        {
            return new WallContourBuildResult(built.Edges, FailureReason: null, [], allDropped);
        }

        string reason = built.Edges.Count < 3
            ? "замкнутый контур не собран — возвращаются только валидные стороны"
            : "контур не замкнулся — возвращаются только валидные стороны";
        return new WallContourBuildResult(built.Edges, reason, hangs, allDropped);
    }

    private static List<OrientedSegment> OrientSegments(IReadOnlyList<WallContourSourceSegment> segments, double tolerance)
    {
        var oriented = new List<OrientedSegment>(segments.Count);

        foreach (WallContourSourceSegment source in segments)
        {
            TopologyPoint delta = source.End - source.Start;
            double length = delta.Length;

            if (length <= tolerance)
            {
                continue;
            }

            oriented.Add(new OrientedSegment(source, source.Start, source.End, delta / length, length));
        }

        return oriented;
    }

    /// <summary>
    /// Для каждого конца участка ищет ближайшее пересечение с любой непараллельной осью
    /// (не только с соседом в жадной цепочке — после merge коллинеарных это критично).
    /// </summary>
    private static CornerParams ConjugateAllPairs(
        IReadOnlyList<OrientedSegment> segments,
        double maxExtension,
        double minTurnSin)
    {
        int count = segments.Count;
        double?[] startParam = new double?[count];
        double?[] endParam = new double?[count];
        double[] startDistance = new double[count];
        double[] endDistance = new double[count];

        for (int index = 0; index < count; index++)
        {
            startDistance[index] = double.MaxValue;
            endDistance[index] = double.MaxValue;
        }

        for (int leftIndex = 0; leftIndex < count; leftIndex++)
        {
            OrientedSegment left = segments[leftIndex];

            for (int rightIndex = leftIndex + 1; rightIndex < count; rightIndex++)
            {
                OrientedSegment right = segments[rightIndex];

                if (Math.Abs(left.Direction.Cross(right.Direction)) < minTurnSin)
                {
                    continue;
                }

                TopologyPoint? hit = PlanarMath.LineIntersection(
                    left.Start,
                    left.Vector,
                    right.Start,
                    right.Vector,
                    ParallelEpsilon);

                if (hit is null)
                {
                    continue;
                }

                double onLeft = (hit.Value - left.Start).Dot(left.Direction);
                double onRight = (hit.Value - right.Start).Dot(right.Direction);

                if (!PlanarMath.IsWithinSegmentBand(onLeft, left.Length, maxExtension)
                    || !PlanarMath.IsWithinSegmentBand(onRight, right.Length, maxExtension))
                {
                    continue;
                }

                // Торец = в пределах maxExtension от tip; mid длинной стены (L>2×ray) по-прежнему не угол.
                if (!PlanarMath.IsNearEndpoint(onLeft, left.Length, maxExtension)
                    || !PlanarMath.IsNearEndpoint(onRight, right.Length, maxExtension))
                {
                    continue;
                }

                TryAssignEndpoint(leftIndex, onLeft, left.Length, startParam, endParam, startDistance, endDistance);
                TryAssignEndpoint(rightIndex, onRight, right.Length, startParam, endParam, startDistance, endDistance);
            }
        }

        bool closeRing = count >= 3 && AllEndpointsClosed(segments, startParam, endParam);
        return new CornerParams(startParam, endParam, closeRing);
    }

    /// <summary>
    /// Жадный tip↔tip bridge для пар висящих tip в пределах maxExtension, где line-intersection не закрыл угол.
    /// Пара допустима только если оба tip ещё без угла (null startParam/endParam).
    /// coincidentTip — зазор, при котором торцы считаются совпавшими. Такая пара мостится и при повороте
    /// меньше minTurnSin: пологий излом (касательная сторона дуги ↔ примыкающая стена) — вершина контура,
    /// а не разрыв фасада. Merge её не берёт (оси не коллинеарны), conjugacy — тоже (почти параллельны).
    /// </summary>
    private static CornerParams BridgeHangTips(
        IReadOnlyList<OrientedSegment> segments,
        CornerParams corners,
        double maxExtension,
        double minTurnSin,
        double coincidentTip)
    {
        int count = segments.Count;
        double?[] startParam = (double?[])corners.StartParam.Clone();
        double?[] endParam = (double?[])corners.EndParam.Clone();

        var tips = new List<(int SegIndex, bool IsStart, TopologyPoint Tip)>();

        for (int index = 0; index < count; index++)
        {
            tips.Add((index, true, segments[index].Start));
            tips.Add((index, false, segments[index].End));
        }

        var candidates = new List<(int TipA, int TipB, double Distance)>();

        for (int tipA = 0; tipA < tips.Count; tipA++)
        {
            (int segA, bool isStartA, TopologyPoint pointA) = tips[tipA];

            for (int tipB = tipA + 1; tipB < tips.Count; tipB++)
            {
                (int segB, bool isStartB, TopologyPoint pointB) = tips[tipB];

                if (segA == segB)
                {
                    continue;
                }

                if (!IsBridgeAssignable(segments, isStartA, segA, startParam, endParam, maxExtension, minTurnSin)
                    || !IsBridgeAssignable(segments, isStartB, segB, startParam, endParam, maxExtension, minTurnSin))
                {
                    continue;
                }

                OrientedSegment left = segments[segA];
                OrientedSegment right = segments[segB];
                double distance = (pointA - pointB).Length;

                if (distance > maxExtension)
                {
                    continue;
                }

                // Почти параллельные оси мостятся только по совпавшим торцам: разрыв фасада между
                // ними — не угол, а вершина пологого излома существует только там, где торцы сошлись.
                if (Math.Abs(left.Direction.Cross(right.Direction)) < minTurnSin && distance > coincidentTip)
                {
                    continue;
                }

                candidates.Add((tipA, tipB, distance));
            }
        }

        candidates.Sort((left, right) => left.Distance.CompareTo(right.Distance));

        var matched = new HashSet<int>();

        foreach ((int tipA, int tipB, _) in candidates)
        {
            if (matched.Contains(tipA) || matched.Contains(tipB))
            {
                continue;
            }

            _ = matched.Add(tipA);
            _ = matched.Add(tipB);

            (int segA, bool isStartA, TopologyPoint pointA) = tips[tipA];
            (int segB, bool isStartB, TopologyPoint pointB) = tips[tipB];
            TopologyPoint midpoint = (pointA + pointB) * 0.5;

            AssignBridgeParam(segments[segA], segA, isStartA, midpoint, startParam, endParam);
            AssignBridgeParam(segments[segB], segB, isStartB, midpoint, startParam, endParam);
        }

        bool closeRing = count >= 3 && AllEndpointsClosed(segments, startParam, endParam);
        return new CornerParams(startParam, endParam, closeRing);
    }

    private static bool IsBridgeAssignable(
        IReadOnlyList<OrientedSegment> segments,
        bool isStart,
        int index,
        double?[] startParam,
        double?[] endParam,
        double maxExtension,
        double minTurnSin)
    {
        if (isStart ? startParam[index] is not null : endParam[index] is not null)
        {
            return false;
        }

        OrientedSegment segment = segments[index];
        TopologyPoint tip = isStart ? segment.Start : segment.End;
        (OrientedSegment? nearest, _) = FindNearestNonParallel(tip, segment, segments, index, minTurnSin);

        if (nearest is null)
        {
            return true;
        }

        return !DiagnoseConjugacyReject(segment, nearest, maxExtension, hangingIsStart: isStart);
    }

    private static void AssignBridgeParam(
        OrientedSegment segment,
        int index,
        bool isStart,
        TopologyPoint midpoint,
        double?[] startParam,
        double?[] endParam)
    {
        double param = (midpoint - segment.Start).Dot(segment.Direction);

        if (isStart)
        {
            if (startParam[index] is null)
            {
                startParam[index] = param;
            }

            return;
        }

        if (endParam[index] is null)
        {
            endParam[index] = param;
        }
    }

    /// <summary>Присваивает пересечение ближайшему концу участка (start или end), не обоим сразу.</summary>
    private static void TryAssignEndpoint(
        int index,
        double parameter,
        double length,
        double?[] startParam,
        double?[] endParam,
        double[] startDistance,
        double[] endDistance)
    {
        double toStart = Math.Abs(parameter);
        double toEnd = Math.Abs(parameter - length);

        if (toStart <= toEnd)
        {
            if (toStart < startDistance[index])
            {
                startDistance[index] = toStart;
                startParam[index] = parameter;
            }

            return;
        }

        if (toEnd < endDistance[index])
        {
            endDistance[index] = toEnd;
            endParam[index] = parameter;
        }
    }

    private static bool AllEndpointsClosed(
        IReadOnlyList<OrientedSegment> segments,
        double?[] startParam,
        double?[] endParam)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (startParam[index] is null || endParam[index] is null)
            {
                return false;
            }
        }

        return true;
    }

    private static EdgeBuildResult BuildEdges(
        IReadOnlyList<OrientedSegment> segments,
        CornerParams corners,
        double maxExtension,
        double naturalGap,
        double tolerance,
        double minTurnSin,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        var edges = new List<WallContourEdge>(segments.Count);
        var hangs = new List<WallContourHangInfo>();
        var dropped = new List<WallContourDroppedInfo>();

        for (int index = 0; index < segments.Count; index++)
        {
            OrientedSegment segment = segments[index];

            if (IsRedundantParallelStub(segment, segments, index, tolerance, maxParallelStubSin, maxParallelStubPerp))
            {
                dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                continue;
            }

            double? start = corners.StartParam[index];
            double? end = corners.EndParam[index];

            InteriorTStub tStub = FindInteriorTStub(segment, segments, index, naturalGap, minTurnSin);

            if (tStub.AtStart || tStub.AtEnd)
            {
                // Угол в T-стыке не строится (ConjugateAllPairs требует торец у обеих осей).
                // Внутренняя перегородка — T с обоих концов либо без угла на втором конце — отбрасывается.
                // Периметральная стена с нормальным углом на другом конце остаётся: T-конец берём по торцу.
                bool startResolvable = tStub.AtStart || start is not null;
                bool endResolvable = tStub.AtEnd || end is not null;

                if ((tStub.AtStart && tStub.AtEnd) || !startResolvable || !endResolvable)
                {
                    dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                    continue;
                }

                start ??= 0;
                end ??= segment.Length;
            }

            if (start is null)
            {
                hangs.Add(Hang(segment, isStart: true, segments, index, minTurnSin));
            }

            if (end is null)
            {
                hangs.Add(Hang(segment, isStart: false, segments, index, minTurnSin));
            }

            if (start is null || end is null || end.Value - start.Value <= tolerance)
            {
                continue;
            }

            TopologyPoint edgeStart = segment.Start + (segment.Direction * start.Value);
            TopologyPoint edgeEnd = segment.Start + (segment.Direction * end.Value);
            edges.Add(new WallContourEdge(
                edgeStart,
                edgeEnd,
                WallContourEdgeKind.Wall,
                segment.Source.SourceId,
                segment.Source.WallDirection));
        }

        return new EdgeBuildResult(edges, hangs, dropped);
    }

    /// <summary>
    /// Торец лежит у start/end чужой оси в пределах tolerance (L-сосед торец-в-торец).
    /// alongEndpointTolerance &gt; 0: помимо евклидова расстояния ≤ tolerance,
    /// проекция tip на ось other должна быть у matched торца в пределах alongEndpointTolerance
    /// (|param| у Start, |param − length| у End).
    /// Исключает «мимо торца хоста» и ложный L «рядом со Start, но проекция в середине».
    /// </summary>
    private static bool IsNearOtherEndpoint(
        TopologyPoint tip,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double minTurnSin,
        double alongEndpointTolerance = 0)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(segments[selfIndex].Direction.Cross(other.Direction)) < minTurnSin)
            {
                continue;
            }

            double param = (tip - other.Start).Dot(other.Direction);

            if ((tip - other.Start).Length <= tolerance
                && (alongEndpointTolerance <= 0 || Math.Abs(param) <= alongEndpointTolerance))
            {
                return true;
            }

            if ((tip - other.End).Length <= tolerance
                && (alongEndpointTolerance <= 0
                    || Math.Abs(param - other.Length) <= alongEndpointTolerance))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Шпора внутрь: T у строгой внутренности чужой оси + второй торец без L-соседа.
    /// Удаляется до conjugacy. Кейс tip у торца хоста (колонна) — в ReclassifyInteriorHangSpurs.
    /// </summary>
    private static (List<OrientedSegment> Kept, List<WallContourDroppedInfo> Dropped) DropInteriorSpurs(
        IReadOnlyList<OrientedSegment> segments,
        double tipTolerance,
        double maxExtension,
        double minTurnSin)
    {
        var kept = new List<OrientedSegment>(segments.Count);
        var dropped = new List<WallContourDroppedInfo>();

        for (int index = 0; index < segments.Count; index++)
        {
            OrientedSegment segment = segments[index];
            InteriorTStub tStub = FindInteriorTStub(segment, segments, index, tipTolerance, minTurnSin);

            if (!tStub.AtStart && !tStub.AtEnd)
            {
                kept.Add(segment);
                continue;
            }

            bool bothT = tStub.AtStart && tStub.AtEnd;
            TopologyPoint freeTip = tStub.AtStart && !tStub.AtEnd
                ? segment.End
                : tStub.AtEnd && !tStub.AtStart
                    ? segment.Start
                    : default;

            // maxExtension — евклид до торца L; tipTolerance — вдоль оси у matched endpoint (column past host).
            bool freeHasLNeighbor = !bothT
                && IsNearOtherEndpoint(
                    freeTip,
                    segments,
                    index,
                    tolerance: maxExtension,
                    minTurnSin: minTurnSin,
                    alongEndpointTolerance: tipTolerance);

            if (bothT || !freeHasLNeighbor)
            {
                dropped.Add(new WallContourDroppedInfo(segment.Source.SourceId));
                continue;
            }

            kept.Add(segment);
        }

        return (kept, dropped);
    }

    /// <summary>
    /// Hang: tip у чужой оси (полоса сегмента) или Δperp ≤ порог до непараллельной прямой,
    /// и второй торец без L → spur (колонна 5214437: tip «мимо» торца хоста, DistanceToLine ≈ порог).
    /// Фасадный разрыв, где второй торец у соседа, остаётся Hang.
    /// L второго торца: анизотропно (ray / naturalGap), как в DropInteriorSpurs.
    /// </summary>
    private static (List<WallContourHangInfo> Hangs, List<WallContourDroppedInfo> Dropped)
        ReclassifyInteriorHangSpurs(
            IReadOnlyList<WallContourHangInfo> hangs,
            IReadOnlyList<OrientedSegment> segments,
            double tipTolerance,
            double maxExtension,
            double minTurnSin)
    {
        var keptHangs = new List<WallContourHangInfo>();
        var dropped = new List<WallContourDroppedInfo>();
        var droppedIds = new HashSet<long>();

        foreach (WallContourHangInfo hang in hangs)
        {
            OrientedSegment? self = null;
            int selfIndex = -1;

            for (int index = 0; index < segments.Count; index++)
            {
                if (segments[index].Source.SourceId == hang.SourceId)
                {
                    self = segments[index];
                    selfIndex = index;
                    break;
                }
            }

            if (self is null)
            {
                keptHangs.Add(hang);
                continue;
            }

            TopologyPoint otherTip = hang.IsStartEnd ? self.End : self.Start;

            // Как DropInteriorSpurs free tip: евклид ≤ ray, вдоль ≤ tipTolerance.
            if (IsNearOtherEndpoint(
                    otherTip,
                    segments,
                    selfIndex,
                    tolerance: maxExtension,
                    minTurnSin: minTurnSin,
                    alongEndpointTolerance: tipTolerance))
            {
                keptHangs.Add(hang);
                continue;
            }

            bool onHost = false;

            for (int index = 0; index < segments.Count; index++)
            {
                if (index == selfIndex || segments[index].Source.SourceId == hang.SourceId)
                {
                    continue;
                }

                OrientedSegment other = segments[index];

                if (Math.Abs(self.Direction.Cross(other.Direction)) < minTurnSin)
                {
                    continue;
                }

                if (PlanarMath.IsNearSegmentBand(
                        hang.EndPoint,
                        other.Start,
                        other.Direction,
                        other.Length,
                        tipTolerance,
                        tipTolerance))
                {
                    onHost = true;
                    break;
                }
            }

            // Tip «мимо» торца: DistanceToLine ≤ порог, но проекция вне полосы сегмента.
            if (!onHost
                && !double.IsPositiveInfinity(hang.NearestNonParallelDistance)
                && hang.NearestNonParallelDistance <= tipTolerance)
            {
                onHost = true;
            }

            if (!onHost)
            {
                keptHangs.Add(hang);
                continue;
            }

            if (droppedIds.Add(hang.SourceId))
            {
                dropped.Add(new WallContourDroppedInfo(hang.SourceId));
            }
        }

        return (keptHangs, dropped);
    }

    /// <summary>
    /// Какие торцы участка приходят во внутренность чужой непараллельной оси (T-стык),
    /// и id первой такой оси — для диагностики.
    /// </summary>
    private static InteriorTStub FindInteriorTStub(
        OrientedSegment segment,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double minTurnSin)
    {
        bool atStart = false;
        bool atEnd = false;
        long culpritId = 0;

        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(segment.Direction.Cross(other.Direction)) < minTurnSin)
            {
                continue;
            }

            bool startHit = PlanarMath.IsNearSegmentInterior(segment.Start, other.Start, other.Direction, other.Length, tolerance);
            bool endHit = PlanarMath.IsNearSegmentInterior(segment.End, other.Start, other.Direction, other.Length, tolerance);

            if (!startHit && !endHit)
            {
                continue;
            }

            atStart |= startHit;
            atEnd |= endHit;

            if (culpritId == 0)
            {
                culpritId = other.Source.SourceId;
            }
        }

        return new InteriorTStub(atStart, atEnd, culpritId);
    }

    /// <summary>
    /// Короткая почти параллельная хорда (типично тесселяция дуги) вдоль более длинного участка контура.
    /// </summary>
    private static bool IsRedundantParallelStub(
        OrientedSegment segment,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double tolerance,
        double maxParallelStubSin,
        double maxParallelStubPerp)
    {
        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (other.Length <= segment.Length + tolerance)
            {
                continue;
            }

            if (Math.Abs(segment.Direction.Cross(other.Direction)) > maxParallelStubSin)
            {
                continue;
            }

            if (PlanarMath.DistanceToLine(segment.Start, other.Start, other.Direction) > maxParallelStubPerp)
            {
                continue;
            }

            if (PlanarMath.SegmentsHaveAlongOverlap(
                    segment.Start,
                    segment.End,
                    other.Start,
                    other.End,
                    other.Direction,
                    tolerance))
            {
                return true;
            }
        }

        return false;
    }

    private static WallContourHangInfo Hang(
        OrientedSegment segment,
        bool isStart,
        IReadOnlyList<OrientedSegment> segments,
        int index,
        double minTurnSin)
    {
        TopologyPoint tip = isStart ? segment.Start : segment.End;
        (_, double distance) = FindNearestNonParallel(tip, segment, segments, index, minTurnSin);

        return new WallContourHangInfo(segment.Source.SourceId, tip, isStart, distance);
    }

    /// <summary>
    /// Валиден ли угол пары self×other (band / торец / нет hit) — те же проверки, что ConjugateAllPairs.
    /// true — пересечение существует и находится у торцов обеих осей, но параметр не назначен
    /// (перебит ближайшим другим углом).
    /// </summary>
    private static bool DiagnoseConjugacyReject(
        OrientedSegment self,
        OrientedSegment other,
        double maxExtension,
        bool hangingIsStart)
    {
        TopologyPoint? hit = PlanarMath.LineIntersection(
            self.Start,
            self.Vector,
            other.Start,
            other.Vector,
            ParallelEpsilon);

        if (hit is null)
        {
            return false;
        }

        double onSelf = (hit.Value - self.Start).Dot(self.Direction);
        double onOther = (hit.Value - other.Start).Dot(other.Direction);

        if (!PlanarMath.IsWithinSegmentBand(onSelf, self.Length, maxExtension)
            || !PlanarMath.IsWithinSegmentBand(onOther, other.Length, maxExtension)
            || !PlanarMath.IsNearEndpoint(onSelf, self.Length, maxExtension)
            || !PlanarMath.IsNearEndpoint(onOther, other.Length, maxExtension))
        {
            return false;
        }

        double toStart = Math.Abs(onSelf);
        double toEnd = Math.Abs(onSelf - self.Length);
        bool hitNearHangingTip = hangingIsStart ? toStart <= toEnd : toEnd <= toStart;

        return hitNearHangingTip;
    }

    private static (OrientedSegment? Nearest, double Distance) FindNearestNonParallel(
        TopologyPoint point,
        OrientedSegment self,
        IReadOnlyList<OrientedSegment> segments,
        int selfIndex,
        double minTurnSin)
    {
        OrientedSegment? nearest = null;
        double nearestDistance = double.PositiveInfinity;

        for (int index = 0; index < segments.Count; index++)
        {
            if (index == selfIndex)
            {
                continue;
            }

            OrientedSegment other = segments[index];

            if (Math.Abs(self.Direction.Cross(other.Direction)) < minTurnSin)
            {
                continue;
            }

            double distance = PlanarMath.DistanceToLine(point, other.Start, other.Direction);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = other;
            }
        }

        return (nearest, nearestDistance);
    }

    private static WallContourBuildResult Failure(
        string reason,
        IReadOnlyList<WallContourHangInfo>? hangs = null,
        IReadOnlyList<WallContourDroppedInfo>? dropped = null) =>
        new([], reason, hangs ?? [], dropped ?? []);

    private readonly record struct InteriorTStub(bool AtStart, bool AtEnd, long CulpritId);

    private sealed record CornerParams(double?[] StartParam, double?[] EndParam, bool CloseRing);

    private sealed record EdgeBuildResult(
        List<WallContourEdge> Edges,
        List<WallContourHangInfo> Hangs,
        List<WallContourDroppedInfo> Dropped);

    private sealed record OrientedSegment(
        WallContourSourceSegment Source,
        TopologyPoint Start,
        TopologyPoint End,
        TopologyPoint Direction,
        double Length)
    {
        public TopologyPoint Vector => End - Start;
    }
}
