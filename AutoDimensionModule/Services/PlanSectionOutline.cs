using Autodesk.Revit.DB;
using GeometryUtils;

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

    // AABB в мире: XY из 2D-бокса, Z у всех углов — секущая Cut Plane (не TopologyPoint).
    internal static XYZ[] Corners(PlanElementOutline box, double cutZ) =>
    [
        TopologyXyz.ToXyz(box.Min, cutZ),
        TopologyXyz.ToXyz(new TopologyPoint(box.Max.X, box.Min.Y), cutZ),
        TopologyXyz.ToXyz(box.Max, cutZ),
        TopologyXyz.ToXyz(new TopologyPoint(box.Min.X, box.Max.Y), cutZ),
    ];

    internal static PlanSectionOutline FromLine(
        TopologyPoint start,
        TopologyPoint end,
        double alongMargin,
        double perpendicularMargin,
        double cutZ)
    {
        TopologyPoint delta = end - start;
        TopologyPoint along = delta.IsZeroLength() ? new TopologyPoint(1, 0) : delta.Normalize();
        TopologyPoint across = new(-along.Y, along.X);
        TopologyPoint center = (start + end) * 0.5;
        TopologyPoint halfAlong = along * ((delta.Length + (alongMargin * 2)) * 0.5);
        TopologyPoint halfAcross = across * perpendicularMargin;
        TopologyPoint[] corners =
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
        return new PlanSectionOutline(new Outline(new XYZ(minX, minY, cutZ - ZHalfExtent), new XYZ(maxX, maxY, cutZ + ZHalfExtent)));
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
