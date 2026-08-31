using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

// Нативный AABB: XY из bbox/линии без изменения исходного бокса; Z всегда Cut Plane (Min/Max = cut ± 5 фут)
// (Outline требует Max > Min по всем осям; общий слой — пересечение по Z всегда есть).
// Bbox вида не проверяем по Z — collector уже оставил только видимые на плане.
internal readonly struct PlanSectionOutline
{
    private const double Epsilon = 1e-6;
    private const double ZHalfExtent = 5.0;

    private readonly Outline _outline;

    private PlanSectionOutline(Outline outline) => _outline = outline;

    internal static double Elevation(ViewPlan view)
    {
        PlanViewRange range = view.GetViewRange();
        double offset = range.GetOffset(PlanViewPlane.CutPlane);
        if (view.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level)
        {
            return level.ProjectElevation + offset;
        }

        return (view.GenLevel?.ProjectElevation ?? view.Origin.Z) + offset;
    }

    internal static PlanSectionOutline FromBoundingBox(BoundingBoxXYZ box, double cutZ) =>
        FromXy(box.Min.X, box.Min.Y, box.Max.X, box.Max.Y, cutZ);

    internal static PlanSectionOutline FromWorldBox(PlanElementOutline box, double cutZ) =>
        FromXy(box.Min.X, box.Min.Y, box.Max.X, box.Max.Y, cutZ);

    // AABB в мире: XY из 2D-бокса, Z у всех углов — секущая Cut Plane.
    internal static XYZ[] Corners(PlanElementOutline box, double cutZ) =>
    [
        new XYZ(box.Min.X, box.Min.Y, cutZ),
        new XYZ(box.Max.X, box.Min.Y, cutZ),
        new XYZ(box.Max.X, box.Max.Y, cutZ),
        new XYZ(box.Min.X, box.Max.Y, cutZ),
    ];

    internal static PlanSectionOutline FromLine(
        XYZ start,
        XYZ end,
        double alongMargin,
        double perpendicularMargin,
        double cutZ)
    {
        XYZ delta = new(end.X - start.X, end.Y - start.Y, 0);
        XYZ along = delta.IsZeroLength() ? XYZ.BasisX : delta.Normalize();
        XYZ across = XYZ.BasisZ.CrossProduct(along);
        XYZ center = new((start.X + end.X) * 0.5, (start.Y + end.Y) * 0.5, cutZ);
        XYZ halfAlong = along * ((delta.GetLength() + (alongMargin * 2)) * 0.5);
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

    internal static PlanSectionOutline FromXy(double minX, double minY, double maxX, double maxY, double cutZ)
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
        XYZ min = new(minX, minY, cutZ - ZHalfExtent);
        XYZ max = new(maxX, maxY, cutZ + ZHalfExtent);
        var outline = new Outline(min, max);
        return new PlanSectionOutline(outline);
    }

    internal bool Intersects(PlanSectionOutline other) =>
        _outline is not null && other._outline is not null && _outline.Intersects(other._outline, 0);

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
