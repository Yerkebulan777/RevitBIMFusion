using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>Ориентированный отрезок на плоскости.</summary>
public readonly record struct PlanarSegment(XYZ Start, XYZ End);

/// <summary>Общая 2D-математика на XYZ: пересечение отрезков, расстояние до прямой, площадь по shoelace-формуле.</summary>
public static class PlanarMath
{
    /// <summary>2D-cross XY (без аллокации <c>CrossProduct</c>).</summary>
    public static double CrossZ(XYZ left, XYZ right) => (left.X * right.Y) - (left.Y * right.X);

    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(XYZ point, XYZ origin, XYZ direction) => Math.Abs(CrossZ(point - origin, direction));

    /// <summary>Строгое пересечение внутренностей отрезков. Параллель, коллинеарность и общий торец — не пересечение.</summary>
    public static bool SegmentsProperlyIntersect(
        XYZ leftStart,
        XYZ leftEnd,
        XYZ rightStart,
        XYZ rightEnd,
        double parallelEpsilon)
    {
        XYZ left = leftEnd - leftStart;
        XYZ right = rightEnd - rightStart;
        double denominator = CrossZ(left, right);
        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return false;
        }

        XYZ delta = rightStart - leftStart;
        double leftParameter = CrossZ(delta, right) / denominator;
        double rightParameter = CrossZ(delta, left) / denominator;
        return leftParameter > parallelEpsilon
            && leftParameter < 1 - parallelEpsilon
            && rightParameter > parallelEpsilon
            && rightParameter < 1 - parallelEpsilon;
    }

    /// <summary>Точка пересечения двух бесконечных прямых или null, если они параллельны.</summary>
    public static XYZ? LineIntersection(XYZ leftStart, XYZ leftDirection, XYZ rightStart, XYZ rightDirection, double parallelEpsilon)
    {
        double denominator = CrossZ(leftDirection, rightDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        XYZ delta = rightStart - leftStart;
        double parameter = CrossZ(delta, rightDirection) / denominator;
        return leftStart + (leftDirection * parameter);
    }

    /// <summary>
    /// Расстояние вдоль луча до пересечения с отрезком, либо null — луч отрезок не задевает
    /// (оси параллельны, пересечение позади старта или вне пределов отрезка).
    /// Оба направления должны быть нормализованы; результат в единицах координат.
    /// </summary>
    public static double? RayHitDistance(
        XYZ rayOrigin,
        XYZ rayDirection,
        XYZ segmentStart,
        XYZ segmentDirection,
        double segmentLength,
        double parallelEpsilon)
    {
        double denominator = CrossZ(rayDirection, segmentDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        XYZ delta = segmentStart - rayOrigin;
        double distance = CrossZ(delta, segmentDirection) / denominator;
        double alongSegment = CrossZ(delta, rayDirection) / denominator;

        return distance > 0 && alongSegment >= 0 && alongSegment <= segmentLength
            ? distance
            : null;
    }

    /// <summary>Площадь замкнутого контура по формуле Shoelace (знак = ориентация обхода).</summary>
    public static double SignedArea(IReadOnlyList<XYZ> polygon)
    {
        double twiceArea = 0;

        for (int index = 0; index < polygon.Count; index++)
        {
            XYZ current = polygon[index];
            XYZ next = polygon[(index + 1) % polygon.Count];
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
        XYZ point,
        XYZ segmentStart,
        XYZ segmentDirection,
        double length,
        double perpTolerance,
        double alongExtension)
    {
        if (length <= 0)
        {
            return false;
        }

        double parameter = (point - segmentStart).DotProduct(segmentDirection);

        return IsWithinSegmentBand(parameter, length, alongExtension)
            && DistanceToLine(point, segmentStart, segmentDirection) <= perpTolerance;
    }

    /// <summary>
    /// Точка в пределах tolerance от внутренности отрезка (не у торцов).
    /// Устойчивее при зазоре между осями Revit.
    /// </summary>
    public static bool IsNearSegmentInterior(
        XYZ point,
        XYZ segmentStart,
        XYZ segmentDirection,
        double length,
        double tolerance)
    {
        if (length <= tolerance)
        {
            return false;
        }

        double parameter = (point - segmentStart).DotProduct(segmentDirection);
        double clamped = Math.Max(0, Math.Min(length, parameter));

        if (clamped <= tolerance || clamped >= length - tolerance)
        {
            return false;
        }

        XYZ closest = segmentStart + (segmentDirection * clamped);
        return (point - closest).GetLength() <= tolerance;
    }

    /// <summary>Перекрытие проекций короткого отрезка на ось более длинного (почти параллельные оси).</summary>
    public static bool SegmentsHaveAlongOverlap(
        XYZ shortStart,
        XYZ shortEnd,
        XYZ longStart,
        XYZ longEnd,
        XYZ longDirection,
        double tolerance)
    {
        double longLength = (longEnd - longStart).DotProduct(longDirection);
        if (longLength <= tolerance)
        {
            return false;
        }

        double shortA = (shortStart - longStart).DotProduct(longDirection);
        double shortB = (shortEnd - longStart).DotProduct(longDirection);
        double shortMin = Math.Min(shortA, shortB);
        double shortMax = Math.Max(shortA, shortB);
        double overlap = Math.Min(longLength, shortMax) - Math.Max(0, shortMin);
        return overlap > tolerance;
    }
}
