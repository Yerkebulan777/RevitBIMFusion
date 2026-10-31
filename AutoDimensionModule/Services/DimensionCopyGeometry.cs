using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Чистые правила переноса: канонизация линии, 1:1 сопоставление хостов, контроль witness и сегментов.
/// Все длины — Revit internal feet; Z не участвует в XY-сравнении.
/// </summary>
internal static class DimensionCopyGeometry
{
    internal readonly record struct HostMatch(int[] TargetBySource, DimensionCopyStatus Status, string Detail);

    internal readonly record struct ChainGeometry(CopyLinePlan Line, IReadOnlyList<CopyWitness> Witnesses);

    /// <summary>Текст источника в пределах допуска от середины вдоль сегмента оставляет копию в штатном положении.</summary>
    internal static bool KeepDefaultTextPosition(XYZ? textOffset, XYZ direction, double tolerance)
        => textOffset is not null && Math.Abs(textOffset.DotProduct(direction)) <= tolerance;

    /// <summary>Номер интервала по порядку фактических сегментов вдоль линии; приближённые witness задают только количество.</summary>
    internal static int[] TextIntervals(IReadOnlyList<double> sortedAlongs, IReadOnlyList<double> segmentOrigins)
    {
        if (segmentOrigins.Count != sortedAlongs.Count - 1)
        {
            return [];
        }

        int[] order = [.. Enumerable.Range(0, segmentOrigins.Count).OrderBy(index => segmentOrigins[index])];
        var intervals = new int[order.Length];
        double previous = double.NegativeInfinity;
        for (int interval = 0; interval < order.Length; interval++)
        {
            int index = order[interval];
            double origin = segmentOrigins[index];
            if (!IsFinite(origin) || origin <= previous + DimensionCopyTolerances.SemanticEpsilon)
            {
                return [];
            }

            intervals[index] = interval;
            previous = origin;
        }

        return intervals;
    }

    internal static bool IsReversed(CopyLinePlan line) =>
        line.Direction.X < -DimensionCopyTolerances.SemanticEpsilon
        || (Math.Abs(line.Direction.X) <= DimensionCopyTolerances.SemanticEpsilon
            && line.Direction.Y < -DimensionCopyTolerances.SemanticEpsilon);

    /// <summary>Каноническое направление линии: сначала +X, при вертикали — +Y.</summary>
    internal static CopyLinePlan Canonical(CopyLinePlan line) => IsReversed(line) ? line.Reversed() : line;

    internal static double Cross(XYZ left, XYZ right) => PlanarMath.CrossZ(left, right);

    /// <summary>
    /// Координата пересечения оси с линией размера. <paramref name="bounded"/> = false — ось бесконечна:
    /// Grid — датум, размер к нему строится и за концами его 3D-линии (концы в видах разных уровней разные).
    /// </summary>
    internal static double? CrossingAlong(CopyLinePlan line, XYZ axisStart, XYZ axisDirection, double axisLength, bool bounded = true)
    {
        double denominator = Cross(line.Direction, axisDirection);
        if (Math.Abs(denominator) < DimensionCopyTolerances.SemanticEpsilon)
        {
            return null;
        }

        XYZ delta = axisStart - line.Start;
        double along = Cross(delta, axisDirection) / denominator;
        double axisPosition = Cross(delta, line.Direction) / denominator;
        return !bounded
            || (axisPosition >= -DimensionCopyTolerances.SemanticEpsilon
                && axisPosition <= axisLength + DimensionCopyTolerances.SemanticEpsilon)
            ? along
            : null;
    }

    /// <summary>
    /// Грань цели для witness стены: та же плоскость (координата вдоль линии в допуске) и перекрытие
    /// поперёк линии с гранью источника. Хост, толщина и Location Line стены не сравниваются: размер
    /// измеряет грань, а стены на этажах отличаются типом, длиной, разбивкой и линией привязки.
    /// Из нескольких — сначала грань с настоящим перекрытием, затем ближайшая по плоскости, затем с большим перекрытием,
    /// затем меньший HostId.
    /// Возвращает индекс в <paramref name="faces"/> или -1.
    /// </summary>
    internal static int SelectFace(CopyWitness witness, IReadOnlyList<CopyFacePlan> faces, DimensionCopyTolerances tolerances)
    {
        const double eps = DimensionCopyTolerances.SemanticEpsilon;
        int best = -1;
        double bestOverlap = 0, bestDelta = 0;
        for (int index = 0; index < faces.Count; index++)
        {
            CopyFacePlan face = faces[index];
            double delta = PlaneDelta(witness, face);
            if (delta > tolerances.PositionFt)
            {
                continue;
            }

            double overlap = Overlap(witness, face);
            if (overlap < -tolerances.PositionFt)
            {
                continue;
            }

            // При допуске в сотни мм в окно попадают и противоположная грань стены, и соседняя стена:
            // сначала настоящее перекрытие, затем ближайшая плоскость, а длинное перекрытие — только при равенстве.
            bool overlaps = overlap > 0;
            bool bestOverlaps = bestOverlap > 0;
            bool sameClass = overlaps == bestOverlaps;
            bool closer = delta < bestDelta - eps;
            bool samePlane = delta <= bestDelta + eps;
            bool moreOverlap = overlap > bestOverlap + eps;
            bool sameOverlap = overlap >= bestOverlap - eps;
            bool better = best < 0
                || (!sameClass && overlaps)
                || (sameClass && (closer || (samePlane && (moreOverlap || (sameOverlap && face.HostId < faces[best].HostId)))));
            if (better)
            {
                (best, bestOverlap, bestDelta) = (index, overlap, delta);
            }
        }

        return best;
    }

    /// <summary>Отклонение грани от плоскости грани источника (по координате вдоль линии).</summary>
    internal static double PlaneDelta(CopyWitness witness, CopyFacePlan face) => Math.Abs(face.Along - witness.Along);

    /// <summary>Перекрытие грани с гранью источника поперёк линии; отрицательное — зазор между ними.</summary>
    internal static double Overlap(CopyWitness witness, CopyFacePlan face)
        => Math.Min(face.OffsetMax, witness.Offset + witness.HalfSpan) - Math.Max(face.OffsetMin, witness.Offset - witness.HalfSpan);

    /// <summary>
    /// Номер интервала между соседними привязками, в который попадает <paramref name="along"/>; за краями — ближайший.
    /// Origin сегмента Revit не обязан быть его серединой, но лежит внутри сегмента.
    /// </summary>
    internal static int IntervalOf(IReadOnlyList<double> sortedAlongs, double along)
    {
        int interval = 0;
        for (int index = 1; index < sortedAlongs.Count - 1 && along >= sortedAlongs[index]; index++)
        {
            interval = index;
        }

        return interval;
    }

    /// <summary>Середина интервала привязок; у размера без сегментов — середина между крайними привязками.</summary>
    internal static double IntervalMid(IReadOnlyList<double> sortedAlongs, int interval, bool whole) =>
        whole
            ? (sortedAlongs[0] + sortedAlongs[^1]) / 2
            : (sortedAlongs[interval] + sortedAlongs[interval + 1]) / 2;

    /// <summary>Середина сегмента на линии размера, XY.</summary>
    internal static XYZ SegmentMid(CopyLinePlan line, IReadOnlyList<double> sortedAlongs, int interval, bool whole) =>
        line.PointAt(IntervalMid(sortedAlongs, interval, whole));

    /// <summary>
    /// Центр грани witness в плане. Линия размера обычно проходит за концами стен, поэтому
    /// точка на самой линии не лежит на стене; центр грани лежит всегда.
    /// </summary>
    internal static XYZ FaceCenter(CopyLinePlan line, CopyWitness witness)
        => line.PointAt(witness.Along) + (line.Normal * witness.Offset);

    internal static IReadOnlyList<double> Along(IReadOnlyList<CopyWitness> witnesses)
        => [.. witnesses.Select(static witness => witness.Along)];

    /// <summary>
    /// Конечная линия по координатам witness у unbound-линии размера: от минимальной до максимальной
    /// с запасом по краям. Координаты <paramref name="alongs"/> отсчитываются от origin вдоль XY-направления.
    /// Возвращает null, если геометрии недостаточно: меньше двух координат, нечисловые значения,
    /// нулевое XY-направление или совпадающие координаты.
    /// </summary>
    internal static CopyLinePlan? BoundUnboundLine(
        XYZ origin,
        XYZ direction,
        IReadOnlyList<double> alongs,
        double paddingFt,
        double minimumLengthFt)
    {
        double projection = Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y));
        if (alongs.Count < 2 || !IsFinite(projection) || projection < DimensionCopyTolerances.SemanticEpsilon
            || !IsFinite(paddingFt) || paddingFt < 0)
        {
            return null;
        }

        double minimum = double.MaxValue;
        double maximum = double.MinValue;
        foreach (double along in alongs)
        {
            if (!IsFinite(along))
            {
                return null;
            }

            minimum = Math.Min(minimum, along);
            maximum = Math.Max(maximum, along);
        }

        if (maximum <= minimum)
        {
            return null;
        }

        XYZ unit = new(direction.X / projection, direction.Y / projection, 0);
        XYZ start = new XYZ(origin.X, origin.Y, 0) + (unit * (minimum - paddingFt));
        XYZ end = new XYZ(origin.X, origin.Y, 0) + (unit * (maximum + paddingFt));
        return CopyLinePlan.TryCreate(start, end, minimumLengthFt);
    }

    /// <summary>NaN и бесконечность проверяются отдельно: double.IsFinite отсутствует в net47.</summary>
    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    internal static IReadOnlyList<double> Intervals(IReadOnlyList<double> alongs)
        => [.. Enumerable.Range(1, Math.Max(alongs.Count - 1, 0)).Select(index => alongs[index] - alongs[index - 1])];

    /// <summary>Сортировка witness по координате вдоль линии; смещение — тайбрейкер для одинаковых координат.</summary>
    internal static IReadOnlyList<CopyWitness> Ordered(IEnumerable<CopyWitness> witnesses)
        => [.. witnesses.OrderBy(static witness => witness.Along).ThenBy(static witness => witness.Offset)];

    internal static CopyChainSignature Signature(CopyLinePlan line, IReadOnlyList<CopyWitness> witnesses)
    {
        bool reversed = IsReversed(line);
        IReadOnlyList<CopyWitness> ordered = Ordered(reversed
            ? witnesses.Select(witness => witness with { Along = line.Length - witness.Along })
            : witnesses);
        return new CopyChainSignature([.. ordered.Select(static witness => witness.HostId)], Along(ordered), line.Length);
    }

    private static bool IsParallel(XYZ left, XYZ right, DimensionCopyTolerances tolerances)
        => Math.Abs(Cross(left, right)) <= tolerances.AngleSin;

    /// <summary>
    /// Линия по протяжённости кусков вдоль <paramref name="frame"/>: каждый кусок — координата центра и полудлина.
    /// Короче <paramref name="minimumFt"/> — null. Так восстанавливается линия размера, у которого нет концов.
    /// </summary>
    internal static CopyLinePlan? LineFromExtent(CopyLinePlan frame, IEnumerable<(double Along, double Half)> parts, double minimumFt)
    {
        double low = double.MaxValue, high = double.MinValue;
        foreach ((double along, double half) in parts)
        {
            low = Math.Min(low, along - half);
            high = Math.Max(high, along + half);
        }

        return high - low < minimumFt ? null : new CopyLinePlan(frame.PointAt(low), frame.Direction, high - low);
    }

    /// <summary>
    /// Существующий размер параллелен планируемой линии, лежит от неё не дальше <see cref="DimensionCopyTolerances.NearbyFt"/>
    /// и перекрывает больше половины её длины: ставить рядом второй такой же незачем. Лёгкое касание
    /// (общий размер фасада, соседняя цепочка) размер не подавляет.
    /// </summary>
    internal static bool IsNearbyParallel(CopySpan planned, CopySpan existing, DimensionCopyTolerances tolerances)
    {
        if (!TryProject(planned, existing, tolerances.NearbyFt, tolerances, out double first, out double last))
        {
            return false;
        }

        double overlap = Math.Min(last, planned.AlongMax) - Math.Max(first, planned.AlongMin);
        return overlap > planned.Length / 2;
    }

    /// <summary>
    /// Существующий размер параллелен планируемой линии, лежит от неё поперёк не дальше <see cref="DimensionCopyTolerances.PositionFt"/>,
    /// а оба конца его привязок вдоль линии отличаются от планируемых не больше чем на <see cref="DimensionCopyTolerances.NearbyFt"/>:
    /// это тот же размер, даже без метки происхождения.
    /// </summary>
    internal static bool IsSameLine(CopySpan planned, CopySpan existing, DimensionCopyTolerances tolerances)
        => TryProject(planned, existing, tolerances.PositionFt, tolerances, out double first, out double last)
            && Math.Abs(first - planned.AlongMin) <= tolerances.NearbyFt
            && Math.Abs(last - planned.AlongMax) <= tolerances.NearbyFt;

    /// <summary>Параллельна ли существующая линия и в пределах <paramref name="offsetLimit"/> поперёк; концы её привязок в координатах планируемой (first ≤ last).</summary>
    private static bool TryProject(CopySpan planned, CopySpan existing, double offsetLimit, DimensionCopyTolerances tolerances, out double first, out double last)
    {
        CopyLinePlan other = existing.Line;
        first = last = 0;
        if (Math.Abs(planned.Line.Offset(other.Start)) > offsetLimit || !IsParallel(planned.Line.Direction, other.Direction, tolerances))
        {
            return false;
        }

        double start = planned.Line.Along(other.PointAt(existing.AlongMin));
        double end = planned.Line.Along(other.PointAt(existing.AlongMax));
        (first, last) = (Math.Min(start, end), Math.Max(start, end));
        return true;
    }

    /// <summary>
    /// Индексы граней, которые лежат не дальше <paramref name="radius"/> от исходной и вдоль линии, и поперёк неё (зазор или перекрытие),
    /// от ближайшей к дальней; при равенстве — меньший HostId, чтобы результат не зависел от порядка перебора.
    /// </summary>
    internal static List<int> OrderNearestFaces(double along, double offsetMin, double offsetMax, double radius, IReadOnlyList<CopyFacePlan> faces)
    {
        var indices = new List<int>();
        for (int index = 0; index < faces.Count; index++)
        {
            if (faces[index].OffsetMax >= offsetMin - radius
                && faces[index].OffsetMin <= offsetMax + radius
                && Math.Abs(faces[index].Along - along) <= radius)
            {
                indices.Add(index);
            }
        }

        indices.Sort((left, right) =>
        {
            int byDistance = Math.Abs(faces[left].Along - along).CompareTo(Math.Abs(faces[right].Along - along));
            return byDistance != 0 ? byDistance : faces[left].HostId.CompareTo(faces[right].HostId);
        });
        return indices;
    }

    internal static bool SameSignature(CopyChainSignature left, CopyChainSignature right, DimensionCopyTolerances tolerances)
    {
        if (left.HostIds.Count != right.HostIds.Count || left.HostIds.Count < 2)
        {
            return false;
        }

        if (Math.Abs(left.Length - right.Length) > tolerances.PositionFt)
        {
            return false;
        }

        for (int index = 0; index < left.HostIds.Count; index++)
        {
            if (left.HostIds[index] != right.HostIds[index]
                || Math.Abs(left.Alongs[index] - right.Alongs[index]) > tolerances.PositionFt)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Целевой хост по расположению, ElementId не сравнивается. Стена — та же линия оси и толщина,
    /// и она проходит через <paramref name="anchor"/> (точку привязки на линии размера): длина и стыки
    /// стен на этажах разные. Grid — только линией: концы оси в виде могут отличаться.
    /// </summary>
    internal static bool SameHostAxis(CopyHostAxis source, XYZ anchor, CopyHostAxis target, DimensionCopyTolerances tolerances)
    {
        if (source.IsGrid != target.IsGrid)
        {
            return false;
        }

        if (!IsParallel(source.Direction, target.Direction, tolerances))
        {
            return false;
        }

        double startOffset = Math.Abs(Cross(target.Start - source.Start, source.Direction));
        double endOffset = Math.Abs(Cross(target.End - source.Start, source.Direction));
        if (startOffset > tolerances.PositionFt || endOffset > tolerances.PositionFt)
        {
            return false;
        }

        if (source.IsGrid)
        {
            return true;
        }

        if (Math.Abs(source.Thickness - target.Thickness) > tolerances.WidthFt)
        {
            return false;
        }

        double along = (anchor - target.Start).DotProduct(target.Direction);
        return along >= -tolerances.PositionFt && along <= target.Length + tolerances.PositionFt;
    }

    /// <summary>
    /// Однозначное взаимно-однозначное соответствие хостов по расположению; <paramref name="anchors"/> —
    /// точка привязки каждого исходного хоста на линии размера. Ноль кандидатов — host-not-found,
    /// больше одного равноценных — ambiguous-host; первый кандидат не выбирается.
    /// </summary>
    internal static HostMatch MatchHosts(
        IReadOnlyList<CopyHostAxis> sources,
        IReadOnlyList<XYZ> anchors,
        IReadOnlyList<CopyHostAxis> targets,
        DimensionCopyTolerances tolerances)
    {
        var candidates = new List<int>[sources.Count];
        for (int index = 0; index < sources.Count; index++)
        {
            candidates[index] = [];
            for (int target = 0; target < targets.Count; target++)
            {
                if (SameHostAxis(sources[index], anchors[index], targets[target], tolerances))
                {
                    candidates[index].Add(target);
                }
            }

            if (candidates[index].Count == 0)
            {
                string kind = sources[index].IsGrid ? "grid" : "wall";
                return new HostMatch(
                    Unmatched(sources.Count),
                    DimensionCopyStatus.HostNotFound,
                    "no " + kind + " at the place of source " + kind + " " + sources[index].HostId);
            }

            if (candidates[index].Count > 1)
            {
                return new HostMatch(
                    Unmatched(sources.Count),
                    DimensionCopyStatus.AmbiguousHost,
                    "host " + sources[index].HostId + ": " + candidates[index].Count + " candidates");
            }
        }

        int[] map = [.. candidates.Select(static list => list[0])];
        if (map.Distinct().Count() != map.Length)
        {
            return new HostMatch(Unmatched(sources.Count), DimensionCopyStatus.AmbiguousHost, "two hosts share a target");
        }

        return new HostMatch(map, DimensionCopyStatus.Ready, string.Empty);

        static int[] Unmatched(int count) => [.. Enumerable.Repeat(-1, count)];
    }

    /// <summary>Приёмка созданной цепочки; значения читаются только после проверки линии и witness.</summary>
    internal static (DimensionCopyStatus Status, string Detail) InspectCreatedChain(ChainGeometry planned, ChainGeometry created, Func<(IReadOnlyList<double> Segments, double? Whole)> readMeasurements, DimensionCopyTolerances tolerances)
    {
        bool direct = PlanarMath.DistanceXy(created.Line.Start, planned.Line.Start) <= tolerances.PositionFt
            && PlanarMath.DistanceXy(created.Line.End, planned.Line.End) <= tolerances.PositionFt;
        bool reversed = PlanarMath.DistanceXy(created.Line.Start, planned.Line.End) <= tolerances.PositionFt
            && PlanarMath.DistanceXy(created.Line.End, planned.Line.Start) <= tolerances.PositionFt;
        if (!direct && !reversed)
        {
            double startDelta = Math.Min(
                PlanarMath.DistanceXy(created.Line.Start, planned.Line.Start),
                PlanarMath.DistanceXy(created.Line.Start, planned.Line.End));
            double endDelta = Math.Min(
                PlanarMath.DistanceXy(created.Line.End, planned.Line.Start),
                PlanarMath.DistanceXy(created.Line.End, planned.Line.End));
            string detail = "created line off the source XY line by "
                + UnitManager.FootToMm(startDelta) + "/" + UnitManager.FootToMm(endDelta) + " mm (start/end)";
            return (DimensionCopyStatus.Rejected, detail);
        }

        // Revit не гарантирует порядок References: обе подписи упорядочиваются в координатах планируемой линии.
        CopyChainSignature expected = Signature(planned.Line, planned.Witnesses);
        CopyChainSignature actual = Signature(planned.Line, created.Witnesses);
        if (!expected.HostIds.SequenceEqual(actual.HostIds))
        {
            string detail = "created hosts " + string.Join("/", actual.HostIds) + " != planned " + string.Join("/", expected.HostIds);
            return (DimensionCopyStatus.Rejected, detail);
        }

        DimensionCopyStatus status = ValidateChain(expected.Alongs, actual.Alongs, tolerances, out string mismatch);
        if (status != DimensionCopyStatus.Ready)
        {
            return (DimensionCopyStatus.Rejected, "created witness mismatch: " + mismatch);
        }

        (IReadOnlyList<double> reported, double? whole) = readMeasurements();
        IReadOnlyList<double> intervals = Intervals(actual.Alongs);
        status = ValidateMeasurements(intervals, reported, whole, tolerances, out mismatch);
        if (status != DimensionCopyStatus.Ready)
        {
            // Хосты и witness уже проверены; Revit может вернуть сегменты в обратном порядке.
            IReadOnlyList<double> backward = [.. intervals.Reverse()];
            status = ValidateMeasurements(backward, reported, whole, tolerances, out _);
        }

        if (status == DimensionCopyStatus.Ready)
        {
            return (DimensionCopyStatus.Ready, string.Empty);
        }

        string measurements = $"created segments mismatch: {mismatch}; between references mm [{Mm(intervals)}]; Revit segments mm [{Mm(reported)}]; "
            + $"source order along mm [{Mm(planned.Witnesses.Select(static witness => witness.Along))}]";
        return (DimensionCopyStatus.SegmentMismatch, measurements);
    }

    private static string Mm(IEnumerable<double> feet) =>
        string.Join(" / ", feet.Select(static value => UnitManager.FootToMm(value, 2).ToString("0.##", CultureInfo.InvariantCulture)));

    /// <summary>Количество witness, порядок, знаковые координаты и положительные интервалы.</summary>
    internal static DimensionCopyStatus ValidateChain(
        IReadOnlyList<double> source,
        IReadOnlyList<double> target,
        DimensionCopyTolerances tolerances,
        out string detail)
    {
        detail = string.Empty;
        if (source.Count != target.Count)
        {
            detail = "witness count " + target.Count + " != " + source.Count;
            return DimensionCopyStatus.SegmentMismatch;
        }

        if (source.Count < 2)
        {
            detail = "fewer than two witnesses";
            return DimensionCopyStatus.SegmentMismatch;
        }

        for (int index = 0; index < source.Count; index++)
        {
            double delta = Math.Abs(target[index] - source[index]);
            if (delta > tolerances.PositionFt)
            {
                detail = "witness " + index + " off by " + UnitManager.FootToMm(delta) + " mm";
                return DimensionCopyStatus.SegmentMismatch;
            }
        }

        for (int index = 1; index < source.Count; index++)
        {
            double sourceGap = source[index] - source[index - 1];
            double targetGap = target[index] - target[index - 1];
            if (sourceGap <= DimensionCopyTolerances.MinimumSegmentFt || targetGap <= DimensionCopyTolerances.MinimumSegmentFt)
            {
                detail = "segment " + index + " is not positive";
                return DimensionCopyStatus.SegmentMismatch;
            }

            double gapDelta = Math.Abs(targetGap - sourceGap);
            if (gapDelta > tolerances.SegmentFt)
            {
                detail = "segment " + index + " off by " + UnitManager.FootToMm(gapDelta) + " mm";
                return DimensionCopyStatus.SegmentMismatch;
            }
        }

        return DimensionCopyStatus.Ready;
    }

    /// <summary>
    /// Сверка геометрических интервалов с тем, что Revit реально вернул: сегменты или единое значение.
    /// </summary>
    internal static DimensionCopyStatus ValidateMeasurements(
        IReadOnlyList<double> intervals,
        IReadOnlyList<double> reported,
        double? wholeValue,
        DimensionCopyTolerances tolerances,
        out string detail)
    {
        detail = string.Empty;
        if (intervals.Count == 0)
        {
            detail = "no intervals";
            return DimensionCopyStatus.SegmentMismatch;
        }

        if (reported.Count > 0)
        {
            if (reported.Count != intervals.Count)
            {
                detail = "segments " + reported.Count + " != " + intervals.Count;
                return DimensionCopyStatus.SegmentMismatch;
            }

            for (int index = 0; index < intervals.Count; index++)
            {
                double delta = Math.Abs(reported[index] - intervals[index]);
                if (delta > tolerances.SegmentFt)
                {
                    detail = "segment " + index + " measured off by " + UnitManager.FootToMm(delta) + " mm";
                    return DimensionCopyStatus.SegmentMismatch;
                }
            }

            return DimensionCopyStatus.Ready;
        }

        if (wholeValue is not double whole)
        {
            detail = "no measured value";
            return DimensionCopyStatus.SegmentMismatch;
        }

        if (intervals.Count != 1)
        {
            detail = "missing segments for " + intervals.Count + " intervals";
            return DimensionCopyStatus.SegmentMismatch;
        }

        double wholeDelta = Math.Abs(whole - intervals[0]);
        if (wholeDelta > tolerances.SegmentFt)
        {
            detail = "length measured off by " + UnitManager.FootToMm(wholeDelta) + " mm";
            return DimensionCopyStatus.SegmentMismatch;
        }

        return DimensionCopyStatus.Ready;
    }
}
