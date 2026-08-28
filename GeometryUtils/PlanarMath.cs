namespace GeometryUtils;

/// <summary>Ориентированный отрезок на плоскости.</summary>
public readonly record struct PlanarSegment(TopologyPoint Start, TopologyPoint End);

/// <summary>Общая 2D-математика на TopologyPoint: пересечение отрезков, расстояние до прямой, площадь по shoelace-формуле.</summary>
public static class PlanarMath
{
    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) => Math.Abs((point - origin).Cross(direction));

    /// <summary>Строгое пересечение внутренностей отрезков. Параллель, коллинеарность и общий торец — не пересечение.</summary>
    public static bool SegmentsProperlyIntersect(
        TopologyPoint leftStart,
        TopologyPoint leftEnd,
        TopologyPoint rightStart,
        TopologyPoint rightEnd,
        double parallelEpsilon)
    {
        TopologyPoint left = leftEnd - leftStart;
        TopologyPoint right = rightEnd - rightStart;
        double denominator = left.Cross(right);
        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return false;
        }

        TopologyPoint delta = rightStart - leftStart;
        double leftParameter = delta.Cross(right) / denominator;
        double rightParameter = delta.Cross(left) / denominator;
        return leftParameter > parallelEpsilon
            && leftParameter < 1 - parallelEpsilon
            && rightParameter > parallelEpsilon
            && rightParameter < 1 - parallelEpsilon;
    }

    /// <summary>Точка пересечения двух бесконечных прямых или null, если они параллельны.</summary>
    public static TopologyPoint? LineIntersection(TopologyPoint leftStart, TopologyPoint leftDirection, TopologyPoint rightStart, TopologyPoint rightDirection, double parallelEpsilon)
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

    /// <summary>Точка в пределах perpTolerance от прямой отрезка,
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

        return IsWithinSegmentBand(parameter, length, alongExtension)
            && DistanceToLine(point, segmentStart, segmentDirection) <= perpTolerance;
    }

    /// <summary>
    /// Точка в пределах tolerance от внутренности отрезка (не у торцов).
    /// Устойчивее при зазоре между осями Revit.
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
}
