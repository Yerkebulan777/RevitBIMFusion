namespace GeometryUtils;

/// <summary>Ориентированный отрезок на плоскости.</summary>
public readonly record struct PlanarSegment(TopologyPoint Start, TopologyPoint End);

/// <summary>Индекс отрезка в исходном списке и нужен ли разворот Start↔End.</summary>
public readonly record struct ContiguousSegmentPlacement(int Index, bool Reversed);

/// <summary>Общая 2D-математика на TopologyPoint: пересечение отрезков, расстояние до прямой, площадь по shoelace-формуле.</summary>
public static class PlanarMath
{
    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) =>
        Math.Abs((point - origin).Cross(direction));

    /// <summary>Точка пересечения двух бесконечных прямых или null, если они параллельны.</summary>
    public static TopologyPoint? LineIntersection(
        TopologyPoint leftStart,
        TopologyPoint leftDirection,
        TopologyPoint rightStart,
        TopologyPoint rightDirection,
        double parallelEpsilon)
    {
        double denominator = leftDirection.Cross(rightDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        TopologyPoint delta = rightStart - leftStart;
        double parameter = delta.Cross(rightDirection) / denominator;
        return leftStart + (leftDirection * parameter);
    }

    /// <summary>
    /// Пересекаются ли два отрезка (включая коллинеарное перекрытие).
    /// parallelEpsilon — порог для определения параллельности (векторное произведение направлений);
    /// tolerance — допуск для проверки принадлежности прямой и перекрытия проекций.
    /// </summary>
    public static bool SegmentsIntersect(
        TopologyPoint leftStart,
        TopologyPoint leftEnd,
        TopologyPoint rightStart,
        TopologyPoint rightEnd,
        double parallelEpsilon,
        double tolerance)
    {
        TopologyPoint leftVector = leftEnd - leftStart;
        TopologyPoint rightVector = rightEnd - rightStart;
        double denominator = leftVector.Cross(rightVector);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            TopologyPoint direction = leftVector.Normalize();

            if (DistanceToLine(rightStart, leftStart, direction) > tolerance)
            {
                return false;
            }

            double rightStartProjection = (rightStart - leftStart).Dot(direction);
            double rightEndProjection = (rightEnd - leftStart).Dot(direction);
            double overlapStart = Math.Max(0, Math.Min(rightStartProjection, rightEndProjection));
            double overlapEnd = Math.Min(leftVector.Length, Math.Max(rightStartProjection, rightEndProjection));
            return overlapStart <= overlapEnd + tolerance;
        }

        TopologyPoint delta = rightStart - leftStart;
        double leftParameter = delta.Cross(rightVector) / denominator;
        double rightParameter = delta.Cross(leftVector) / denominator;
        double leftTolerance = tolerance / Math.Max(leftVector.Length, tolerance);
        double rightTolerance = tolerance / Math.Max(rightVector.Length, tolerance);
        return leftParameter >= -leftTolerance
            && leftParameter <= 1 + leftTolerance
            && rightParameter >= -rightTolerance
            && rightParameter <= 1 + rightTolerance;
    }

    /// <summary>
    /// Расстояние вдоль луча до пересечения с отрезком, либо null — луч отрезок не задевает
    /// (оси параллельны, пересечение позади старта или вне пределов отрезка).
    /// Оба направления должны быть нормализованы; результат в единицах координат.
    /// </summary>
    public static double? RayHitDistance(
        TopologyPoint rayOrigin,
        TopologyPoint rayDirection,
        TopologyPoint segmentStart,
        TopologyPoint segmentDirection,
        double segmentLength,
        double parallelEpsilon)
    {
        double denominator = rayDirection.Cross(segmentDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        TopologyPoint delta = segmentStart - rayOrigin;
        double distance = delta.Cross(segmentDirection) / denominator;
        double alongSegment = delta.Cross(rayDirection) / denominator;

        return distance > 0 && alongSegment >= 0 && alongSegment <= segmentLength
            ? distance
            : null;
    }

    /// <summary>Площадь замкнутого контура по формуле Shoelace (знак = ориентация обхода).</summary>
    public static double SignedArea(IReadOnlyList<TopologyPoint> polygon)
    {
        double twiceArea = 0;

        for (int index = 0; index < polygon.Count; index++)
        {
            TopologyPoint current = polygon[index];
            TopologyPoint next = polygon[(index + 1) % polygon.Count];
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea * 0.5;
    }

    /// <summary>Параметр вдоль оси в полосе [−maxExtension, length + maxExtension].</summary>
    public static bool IsWithinSegmentBand(double parameter, double length, double maxExtension) =>
        parameter >= -maxExtension && parameter <= length + maxExtension;

    /// <summary>Параметр у start (≤ extension) или end (≥ length − extension).</summary>
    public static bool IsNearEndpoint(double parameter, double length, double extension) =>
        parameter <= extension || parameter >= length - extension;

    /// <summary>Точка на строгой внутренности отрезка (не у торцов), в пределах tolerance до прямой.</summary>
    public static bool IsPointOnSegmentInterior(
        TopologyPoint point,
        TopologyPoint segmentStart,
        TopologyPoint segmentDirection,
        double length,
        double tolerance)
    {
        double parameter = (point - segmentStart).Dot(segmentDirection);

        return parameter > tolerance && parameter < length - tolerance && DistanceToLine(point, segmentStart, segmentDirection) <= tolerance;
    }

    /// <summary>
    /// Точка в пределах perpTolerance от прямой отрезка,
    /// с параметром в полосе [−alongExtension, length + alongExtension]
    /// (включая торцы и небольшой вылет вдоль оси).
    /// </summary>
    public static bool IsNearSegmentBand(
        TopologyPoint point,
        TopologyPoint segmentStart,
        TopologyPoint segmentDirection,
        double length,
        double perpTolerance,
        double alongExtension)
    {
        if (length <= 0)
        {
            return false;
        }

        double parameter = (point - segmentStart).Dot(segmentDirection);

        return parameter >= -alongExtension && parameter <= length + alongExtension && DistanceToLine(point, segmentStart, segmentDirection) <= perpTolerance;
    }

    /// <summary>
    /// Точка в пределах tolerance от внутренности отрезка (не у торцов).
    /// Устойчивее IsPointOnSegmentInterior при зазоре между осями Revit.
    /// </summary>
    public static bool IsNearSegmentInterior(
        TopologyPoint point,
        TopologyPoint segmentStart,
        TopologyPoint segmentDirection,
        double length,
        double tolerance)
    {
        if (length <= tolerance)
        {
            return false;
        }

        double parameter = (point - segmentStart).Dot(segmentDirection);
        double clamped = Math.Max(0, Math.Min(length, parameter));

        if (clamped <= tolerance || clamped >= length - tolerance)
        {
            return false;
        }

        TopologyPoint closest = segmentStart + (segmentDirection * clamped);
        return (point - closest).Length <= tolerance;
    }

    /// <summary>Перекрытие проекций короткого отрезка на ось более длинного (почти параллельные оси).</summary>
    public static bool SegmentsHaveAlongOverlap(
        TopologyPoint shortStart,
        TopologyPoint shortEnd,
        TopologyPoint longStart,
        TopologyPoint longEnd,
        TopologyPoint longDirection,
        double tolerance)
    {
        double longLength = (longEnd - longStart).Dot(longDirection);
        if (longLength <= tolerance)
        {
            return false;
        }

        double shortA = (shortStart - longStart).Dot(longDirection);
        double shortB = (shortEnd - longStart).Dot(longDirection);
        double shortMin = Math.Min(shortA, shortB);
        double shortMax = Math.Max(shortA, shortB);
        double overlap = Math.Min(longLength, shortMax) - Math.Max(0, shortMin);
        return overlap > tolerance;
    }

    /// <summary>
    /// Упорядочивает отрезки в непрерывную цепочку: попарно сопоставляет ближайшие торцы
    /// (сортировка по расстоянию, каждый торец — не более одной связи), затем обходит связи.
    /// Связи без ограничения длины — см. OrderContiguousComponents с порогом.
    /// </summary>
    public static List<ContiguousSegmentPlacement> OrderContiguousSegments(IReadOnlyList<PlanarSegment> segments) =>
        [.. OrderContiguousComponents(segments).SelectMany(static component => component)];

    /// <summary>
    /// То же сопоставление торцов, что OrderContiguousSegments, но отдельный список
    /// на каждую связную компоненту. maxEndpointGap отсекает пары торцов дальше порога
    /// (без порога — как раньше: все торцы получат пару, даже через весь план).
    /// </summary>
    public static List<List<ContiguousSegmentPlacement>> OrderContiguousComponents(
        IReadOnlyList<PlanarSegment> segments,
        double maxEndpointGap = double.PositiveInfinity)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        int count = segments.Count;

        if (count == 0)
        {
            return [];
        }

        int[] links = new int[count * 2];
        for (int index = 0; index < links.Length; index++)
        {
            links[index] = -1;
        }

        MatchNearestEndpoints(segments, links, maxEndpointGap);

        bool[] visited = new bool[count];
        var components = new List<List<ContiguousSegmentPlacement>>();

        for (int startIndex = 0; startIndex < count; startIndex++)
        {
            if (visited[startIndex])
            {
                continue;
            }

            var chain = new List<ContiguousSegmentPlacement>();
            AppendComponentWalk(startIndex, segments, links, visited, chain);
            components.Add(chain);
        }

        return components;
    }

    private static void MatchNearestEndpoints(IReadOnlyList<PlanarSegment> segments, int[] links, double maxEndpointGap)
    {
        int count = segments.Count;
        var candidates = new List<EndpointPair>(count * count * 4);

        for (int leftIndex = 0; leftIndex < count; leftIndex++)
        {
            PlanarSegment left = segments[leftIndex];

            for (int rightIndex = leftIndex + 1; rightIndex < count; rightIndex++)
            {
                PlanarSegment right = segments[rightIndex];
                candidates.Add(new EndpointPair(EndpointId(leftIndex, isStart: true), EndpointId(rightIndex, isStart: true), left.Start.DistanceTo(right.Start)));
                candidates.Add(new EndpointPair(EndpointId(leftIndex, isStart: true), EndpointId(rightIndex, isStart: false), left.Start.DistanceTo(right.End)));
                candidates.Add(new EndpointPair(EndpointId(leftIndex, isStart: false), EndpointId(rightIndex, isStart: true), left.End.DistanceTo(right.Start)));
                candidates.Add(new EndpointPair(EndpointId(leftIndex, isStart: false), EndpointId(rightIndex, isStart: false), left.End.DistanceTo(right.End)));
            }
        }

        candidates.Sort(static (left, right) => left.Distance.CompareTo(right.Distance));

        bool[] used = new bool[count * 2];
        foreach (EndpointPair candidate in candidates)
        {
            if (candidate.Distance > maxEndpointGap || used[candidate.Left] || used[candidate.Right])
            {
                continue;
            }

            used[candidate.Left] = true;
            used[candidate.Right] = true;
            links[candidate.Left] = candidate.Right;
            links[candidate.Right] = candidate.Left;
        }
    }

    private static void AppendComponentWalk(
        int startIndex,
        IReadOnlyList<PlanarSegment> segments,
        int[] links,
        bool[] visited,
        List<ContiguousSegmentPlacement> chain)
    {
        bool reversed = ShouldStartReversed(startIndex, links);
        chain.Add(new ContiguousSegmentPlacement(startIndex, reversed));
        visited[startIndex] = true;

        int tip = reversed ? EndpointId(startIndex, isStart: true) : EndpointId(startIndex, isStart: false);

        while (links[tip] >= 0)
        {
            int partnerEndpoint = links[tip];
            int partnerIndex = partnerEndpoint / 2;

            if (visited[partnerIndex])
            {
                break;
            }

            bool partnerAtStart = partnerEndpoint % 2 == 0;
            chain.Add(new ContiguousSegmentPlacement(partnerIndex, !partnerAtStart));
            visited[partnerIndex] = true;

            tip = partnerAtStart ? EndpointId(partnerIndex, isStart: false) : EndpointId(partnerIndex, isStart: true);
        }
    }

    private static bool ShouldStartReversed(int segmentIndex, int[] links) =>
        links[EndpointId(segmentIndex, isStart: true)] >= 0 && links[EndpointId(segmentIndex, isStart: false)] < 0;

    private static int EndpointId(int segmentIndex, bool isStart) => (segmentIndex * 2) + (isStart ? 0 : 1);

    private readonly record struct EndpointPair(int Left, int Right, double Distance);
}

/// <summary>Ось стены для ray-fallback привязки грани к элементу (шаг 6.4 AutoDimension).</summary>
public readonly record struct RayAxis(TopologyPoint Start, TopologyPoint Direction, double Length, double HalfWidth);

/// <summary>
/// Ray-fallback привязки (шаг 6.4 AutoDimension): луч от середины кривой finish-контура по наружной
/// нормали петли до ближайшей стены. Ось стены — цель, грань = ось минус HalfWidth.
/// </summary>
public static class RayCast
{
    /// <summary>
    /// Наружная нормаль к хорде сегмента петли: interior слева от обхода (CCW) → наружу направо от хода,
    /// CW — наоборот. Всегда нормализована — снимает зависимость порога приёмки от длины грани.
    /// </summary>
    public static TopologyPoint OutwardNormal(TopologyPoint chord, bool ccwLoop)
    {
        TopologyPoint outward = ccwLoop
            ? new TopologyPoint(chord.Y, -chord.X)
            : new TopologyPoint(-chord.Y, chord.X);
        return outward.Normalize();
    }

    /// <summary>
    /// Ближайшая ось, чья грань (пересечение луча с осью минус HalfWidth) не дальше maxFaceDistance.
    /// Перпендикулярный допуск — |dot| &lt; perpendicularSin (оси и луч нормализованы). Возвращает индекс
    /// в axes либо −1; faceDistance — дистанция до грани победителя (0 при промахе); perpendicularAxes —
    /// сколько осей прошло фильтр перпендикулярности; nearestFaceDistance — ближайшая грань среди всех
    /// перпендикулярных осей без учёта maxFaceDistance (+∞ если таких нет) — для диагностики промаха.
    /// </summary>
    public static int NearestFaceAxis(
        TopologyPoint rayOrigin,
        TopologyPoint rayDirection,
        IReadOnlyList<RayAxis> axes,
        double maxFaceDistance,
        double perpendicularSin,
        double parallelEpsilon,
        out double faceDistance,
        out int perpendicularAxes,
        out double nearestFaceDistance)
    {
        faceDistance = 0;
        perpendicularAxes = 0;
        nearestFaceDistance = double.PositiveInfinity;
        int bestIndex = -1;
        double best = double.PositiveInfinity;

        for (int index = 0; index < axes.Count; index++)
        {
            RayAxis axis = axes[index];

            if (Math.Abs(rayDirection.Dot(axis.Direction)) >= perpendicularSin)
            {
                continue;
            }

            perpendicularAxes++;

            double? axisDistance = PlanarMath.RayHitDistance(
                rayOrigin, rayDirection, axis.Start, axis.Direction, axis.Length, parallelEpsilon);

            if (axisDistance is null)
            {
                continue;
            }

            double current = Math.Max(0, axisDistance.Value - axis.HalfWidth);

            if (current < nearestFaceDistance)
            {
                nearestFaceDistance = current;
            }

            if (current <= maxFaceDistance && current < best)
            {
                best = current;
                bestIndex = index;
            }
        }

        if (bestIndex >= 0)
        {
            faceDistance = best;
        }

        return bestIndex;
    }
}
