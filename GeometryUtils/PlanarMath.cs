using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>Ориентированный отрезок на плоскости.</summary>
public readonly record struct PlanarSegment(XYZ Start, XYZ End);

/// <summary>Общая 2D-математика на XYZ: пересечение отрезков, расстояние до прямой, площадь, точка в полигоне.</summary>
public static class PlanarMath
{
    /// <summary>2D-cross XY (без аллокации <c>CrossProduct</c>).</summary>
    public static double CrossZ(XYZ left, XYZ right) => (left.X * right.Y) - (left.Y * right.X);

    /// <summary>Удлиняет оба конца отрезка на <paramref name="overhang"/> вдоль направления; нулевая длина — без изменений.</summary>
    public static (XYZ Start, XYZ End) ExtendEnds(XYZ start, XYZ end, double overhang)
    {
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            return (start, end);
        }

        XYZ shift = delta.Normalize() * overhang;
        return (start - shift, end + shift);
    }

    /// <summary>Расстояние между точками в плане (Z не учитывается).</summary>
    public static double DistanceXy(XYZ left, XYZ right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(XYZ point, XYZ origin, XYZ direction) => Math.Abs(CrossZ(point - origin, direction));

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
    /// <paramref name="segmentMargin"/> расширяет отрезок за оба торца: торец стены ловится
    /// в пределах её полутолщины. <paramref name="includeOrigin"/> считает попаданием и старт луча
    /// (конец уже лежит на оси). Оба направления нормализованы; результат в единицах координат.
    /// </summary>
    public static double? RayHitDistance(
        XYZ rayOrigin,
        XYZ rayDirection,
        XYZ segmentStart,
        XYZ segmentDirection,
        double segmentLength,
        double parallelEpsilon,
        double segmentMargin = 0,
        bool includeOrigin = false)
    {
        double denominator = CrossZ(rayDirection, segmentDirection);

        if (Math.Abs(denominator) <= parallelEpsilon)
        {
            return null;
        }

        XYZ delta = segmentStart - rayOrigin;
        double distance = CrossZ(delta, segmentDirection) / denominator;
        double alongSegment = CrossZ(delta, rayDirection) / denominator;
        bool ahead = includeOrigin ? distance >= 0 : distance > 0;

        return ahead
            && alongSegment >= -segmentMargin
            && alongSegment <= segmentLength + segmentMargin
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

    /// <summary>Центроид площади замкнутого контура (XY). Меньше 3 точек или нулевая площадь — среднее вершин. Z — у первой точки.</summary>
    public static XYZ Centroid(IReadOnlyList<XYZ> polygon)
    {
        if (polygon.Count < 3)
        {
            return VectorHelper.CalculateCentroid(polygon);
        }

        double twiceArea = 0;
        double sumX = 0;
        double sumY = 0;

        for (int index = 0; index < polygon.Count; index++)
        {
            XYZ current = polygon[index];
            XYZ next = polygon[(index + 1) % polygon.Count];
            double cross = (current.X * next.Y) - (next.X * current.Y);
            twiceArea += cross;
            sumX += (current.X + next.X) * cross;
            sumY += (current.Y + next.Y) * cross;
        }

        if (Math.Abs(twiceArea) < 1e-12)
        {
            return VectorHelper.CalculateCentroid(polygon);
        }

        double factor = 1.0 / (3.0 * twiceArea);
        return new XYZ(sumX * factor, sumY * factor, polygon[0].Z);
    }

    /// <summary>Точка внутри замкнутого полигона (луч в XY, правило чётности).</summary>
    public static bool IsPointInsidePolygon(XYZ point, IReadOnlyList<XYZ> polygon)
    {
        if (polygon.Count < 3)
        {
            return false;
        }

        double x = point.X;
        double y = point.Y;
        bool inside = false;

        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            double xi = polygon[i].X;
            double yi = polygon[i].Y;
            double xj = polygon[j].X;
            double yj = polygon[j].Y;

            if ((yi > y) != (yj > y) && x < ((xj - xi) * (y - yi) / (yj - yi)) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Точка внутри полигона с дырами: XOR правила чётности по контурам, ориентация не важна.</summary>
    public static bool IsPointInsidePolygon(XYZ point, IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        bool inside = false;

        foreach (IReadOnlyList<XYZ> loop in loops)
        {
            inside ^= IsPointInsidePolygon(point, loop);
        }

        return inside;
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
