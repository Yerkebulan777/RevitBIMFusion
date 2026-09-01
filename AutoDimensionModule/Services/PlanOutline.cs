using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Нативный AABB: XY из bbox/линии без правки; Z всегда Cut Plane (Min/Max = cut ± 5 фут)
// (Outline требует Max > Min по всем осям; общий слой — пересечение по Z всегда есть).
// Bbox вида не проверяем по Z — collector уже оставил только видимые на плане.
internal static class PlanOutline
{
    private const double Epsilon = 1e-7;
    private const double ZHalfExtent = 5.0;

    internal static Outline FromLine(XYZ start, XYZ end, double alongMargin, double perpendicularMargin, double cutZ)
    {
        double deltaX = end.X - start.X;
        double deltaY = end.Y - start.Y;
        XYZ delta = new(deltaX, deltaY, 0);
        XYZ along = delta.IsZeroLength() ? XYZ.BasisX : delta.Normalize();
        XYZ across = XYZ.BasisZ.CrossProduct(along);
        double centerX = (start.X + end.X) * 0.5;
        double centerY = (start.Y + end.Y) * 0.5;
        XYZ center = new(centerX, centerY, cutZ);
        double halfAlongLength = (delta.GetLength() + (alongMargin * 2)) * 0.5;
        XYZ halfAlong = along * halfAlongLength;
        XYZ halfAcross = across * perpendicularMargin;
        XYZ[] corners =
        [
            center + halfAlong + halfAcross,
            center + halfAlong - halfAcross,
            center - halfAlong + halfAcross,
            center - halfAlong - halfAcross,
        ];

        double minX = corners[0].X;
        double maxX = corners[0].X;
        double minY = corners[0].Y;
        double maxY = corners[0].Y;
        for (int i = 1; i < corners.Length; i++)
        {
            minX = Math.Min(minX, corners[i].X);
            maxX = Math.Max(maxX, corners[i].X);
            minY = Math.Min(minY, corners[i].Y);
            maxY = Math.Max(maxY, corners[i].Y);
        }

        return FromXy(minX, minY, maxX, maxY, cutZ);
    }

    internal static Outline FromXy(double minX, double minY, double maxX, double maxY, double cutZ)
    {
        if (minX > maxX)
        {
            (minX, maxX) = (maxX, minX);
        }

        if (minY > maxY)
        {
            (minY, maxY) = (maxY, minY);
        }

        EnsureSize(ref minX, ref maxX);
        EnsureSize(ref minY, ref maxY);
        double minZ = cutZ - ZHalfExtent;
        double maxZ = cutZ + ZHalfExtent;
        XYZ minimum = new(minX, minY, minZ);
        XYZ maximum = new(maxX, maxY, maxZ);
        return new Outline(minimum, maximum);
    }

    internal static XYZ[] Corners(Outline outline, double cutZ)
    {
        XYZ min = outline.MinimumPoint;
        XYZ max = outline.MaximumPoint;
        return
        [
            new XYZ(min.X, min.Y, cutZ),
            new XYZ(max.X, min.Y, cutZ),
            new XYZ(max.X, max.Y, cutZ),
            new XYZ(min.X, max.Y, cutZ),
        ];
    }

    private static void EnsureSize(ref double min, ref double max)
    {
        if (max - min >= Epsilon)
        {
            return;
        }

        double mid = (min + max) * 0.5;
        min = mid - Epsilon;
        max = mid + Epsilon;
    }
}
