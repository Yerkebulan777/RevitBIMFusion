namespace GeometryUtils;

/// <summary>Ориентированный отрезок на плоскости.</summary>
public readonly record struct PlanarSegment(TopologyPoint Start, TopologyPoint End);

/// <summary>Общая 2D-математика на TopologyPoint: пересечение отрезков, расстояние до прямой, площадь по shoelace-формуле.</summary>
public static class PlanarMath
{
    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) => Math.Abs((point - origin).Cross(direction));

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

        return parameter >= -alongExtension && parameter <= length + alongExtension && DistanceToLine(point, segmentStart, segmentDirection) <= perpTolerance;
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

/// <summary>Ось стены для ray-fallback привязки грани к элементу (шаг 6.4 AutoDimension).</summary>
public readonly record struct RayAxis(TopologyPoint Start, TopologyPoint Direction, double Length, double HalfWidth);

/// <summary>
/// Ray-fallback привязки (шаг 6.4 AutoDimension): луч от середины кривой finish-контура по наружной
/// нормали петли до ближайшей стены. Ось стены — цель, грань = ось минус HalfWidth.
/// </summary>
public static class RayCast
{
    /// <summary>
    /// Ближайшая ось, чья грань (пересечение луча с осью минус HalfWidth) не дальше maxFaceDistance.
    /// Перпендикулярный допуск — |dot| &lt; perpendicularSin (оси и луч нормализованы). Возвращает индекс
    /// в axes либо −1; faceDistance — дистанция до грани победителя (0 при промахе); nearestFaceDistance —
    /// ближайшая грань среди всех перпендикулярных осей без учёта maxFaceDistance (+∞ если таких нет) —
    /// для диагностики промаха.
    /// </summary>
    public static int NearestFaceAxis(
        TopologyPoint rayOrigin,
        TopologyPoint rayDirection,
        IReadOnlyList<RayAxis> axes,
        double maxFaceDistance,
        double perpendicularSin,
        double parallelEpsilon,
        out double faceDistance,
        out double nearestFaceDistance)
    {
        faceDistance = 0;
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
