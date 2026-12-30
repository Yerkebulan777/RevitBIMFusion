using Autodesk.Revit.DB;

namespace GeometryUtils;

public readonly record struct PlanarSegment(XYZ Start, XYZ End);

public static class PlanarMath
{
    public static double CrossZ(XYZ left, XYZ right) => (left.X * right.Y) - (left.Y * right.X);

    public static XYZ Flatten(XYZ point) => new(point.X, point.Y, 0);

    // Общая длина двух отрезков на оси; отрицательное значение — зазор между ними.
    public static double Overlap(double firstMin, double firstMax, double secondMin, double secondMax) =>
        Math.Min(firstMax, secondMax) - Math.Max(firstMin, secondMin);

    public static double LengthXy(XYZ vector) => Math.Sqrt((vector.X * vector.X) + (vector.Y * vector.Y));

    public static double DistanceXy(XYZ left, XYZ right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    public static double DistanceToLine(XYZ point, XYZ origin, XYZ direction) => Math.Abs(CrossZ(point - origin, direction));

    // XY-расстояние до ближайшей точки отрезка (концы включены), по проекции с зажимом.
    public static double DistanceToSegment(XYZ point, XYZ start, XYZ end)
    {
        XYZ delta = new(end.X - start.X, end.Y - start.Y, 0);
        double lengthSquared = delta.DotProduct(delta);
        double fraction = lengthSquared > 0 ? (point - start).DotProduct(delta) / lengthSquared : 0;
        double along = Math.Max(0, Math.Min(1, fraction));
        XYZ closest = new(start.X + (delta.X * along), start.Y + (delta.Y * along), point.Z);
        return DistanceXy(point, closest);
    }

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

    public static bool IsPointInsidePolygon(XYZ point, IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        bool inside = false;

        foreach (IReadOnlyList<XYZ> loop in loops)
        {
            inside ^= IsPointInsidePolygon(point, loop);
        }

        return inside;
    }

    public static bool IsWithinSegmentBand(double parameter, double length, double maxExtension) =>
        parameter >= -maxExtension && parameter <= length + maxExtension;

    public static bool IsNearEndpoint(double parameter, double length, double extension) =>
        parameter <= extension || parameter >= length - extension;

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
        double overlap = Overlap(0, longLength, shortMin, shortMax);
        return overlap > tolerance;
    }
}
