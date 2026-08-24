using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Шаг 2.5: шар Ø BoundaryIdSphereDiameterMm. Z = секущая Cut Plane диапазона вида.
// Поиск: FilteredElementCollector(doc, view.Id) ∩ Walls/Columns ∩
// LogicalAnd(BoundingBoxIntersectsFilter, ElementIntersectsSolidFilter).
// Скрытая отделка не попадает. Разделители шаром не ищем.
internal static class RoomBoundarySphereProbe
{
    private static readonly BuiltInCategory[] _hostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    private static readonly double _radiusFt =
        UnitManager.MmToFoot(DimensionThresholds.BoundaryIdSphereDiameterMm) * 0.5;

    private static readonly double _outwardFt = UnitManager.MmToFoot(DimensionThresholds.BoundaryIdSphereOutwardMm);

    public static Solid? TryCreateSphere()
    {
        try
        {
            Arc arc = Arc.Create(new XYZ(0, 0, -_radiusFt), new XYZ(0, 0, _radiusFt), new XYZ(_radiusFt, 0, 0));
            Line axis = Line.CreateBound(new XYZ(0, 0, _radiusFt), new XYZ(0, 0, -_radiusFt));
            CurveLoop loop = new();
            loop.Append(arc);
            loop.Append(axis);
            var frame = new Frame(XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ);
            return GeometryCreationUtilities.CreateRevolvedGeometry(frame, [loop], 0, 2.0 * Math.PI);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    public static double CutPlaneElevation(ViewPlan view)
    {
        PlanViewRange range = view.GetViewRange();
        double offset = range.GetOffset(PlanViewPlane.CutPlane);
        if (view.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level)
        {
            return level.ProjectElevation + offset;
        }

        return (view.GenLevel?.ProjectElevation ?? view.Origin.Z) + offset;
    }

    public static ElementId Resolve(ViewPlan view, Room room, XYZ midpoint, IList<XYZ> points, Solid? sphereAtOrigin, double cutPlaneZ)
    {
        if (sphereAtOrigin is null || !TryCenter(room, midpoint, points, cutPlaneZ, out XYZ center))
        {
            return ElementId.InvalidElementId;
        }

        return CollectSolidHits(view, center, sphereAtOrigin);
    }

    private static bool TryCenter(Room room, XYZ midpoint, IList<XYZ> points, double cutPlaneZ, out XYZ center)
    {
        center = XYZ.Zero;
        int middle = (points.Count - 1) / 2;
        if (points.Count < 2
            || points[0].IsAlmostEqualTo(points[^1])
            || points[middle].IsAlmostEqualTo(points[middle + 1]))
        {
            return false;
        }

        if (!GeometryHelper.TryResolveOutwardNormalByWinding(
                Line.CreateBound(points[middle], points[middle + 1]),
                room,
                DimensionThresholds.RoomPolygonProbeMm,
                out XYZ outward))
        {
            return false;
        }

        (double x, double y, double z) = RoomBoundarySpherePose.Center(
            midpoint.X, midpoint.Y, outward.X, outward.Y, cutPlaneZ, _outwardFt);
        center = new XYZ(x, y, z);
        return true;
    }

    private static ElementId CollectSolidHits(ViewPlan view, XYZ center, Solid sphereAtOrigin)
    {
        var min = new XYZ(center.X - _radiusFt, center.Y - _radiusFt, center.Z - _radiusFt);
        var max = new XYZ(center.X + _radiusFt, center.Y + _radiusFt, center.Z + _radiusFt);
        var outline = new Outline(min, max);

        IList<Element> hits;
        try
        {
            Solid sphere = SolidUtils.CreateTransformed(sphereAtOrigin, Transform.CreateTranslation(center));
            hits = new FilteredElementCollector(view.Document, view.Id)
                .WherePasses(new ElementMulticategoryFilter(_hostCategories))
                .WherePasses(new LogicalAndFilter(
                    new BoundingBoxIntersectsFilter(outline),
                    new ElementIntersectsSolidFilter(sphere)))
                .WhereElementIsNotElementType()
                .ToElements();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return ElementId.InvalidElementId;
        }

        ElementId best = ElementId.InvalidElementId;
        double bestDistance = double.PositiveInfinity;
        foreach (Element element in hits)
        {
            double distance = DistanceXy(center, element);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = element.Id;
            }
        }

        return best;
    }

    private static double DistanceXy(XYZ probe, Element element)
    {
        if (element.Location is LocationCurve { Curve: { } curve })
        {
            return DistanceToCurveXy(probe, curve);
        }

        if (element.Location is LocationPoint { Point: { } point })
        {
            return Hypot(point.X - probe.X, point.Y - probe.Y);
        }

        return double.PositiveInfinity;
    }

    private static double DistanceToCurveXy(XYZ probe, Curve curve)
    {
        XYZ onCurve = new(probe.X, probe.Y, curve.GetEndPoint(0).Z);
        IntersectionResult? projection = curve.Project(onCurve);
        if (projection is null)
        {
            return double.PositiveInfinity;
        }

        XYZ point = projection.XYZPoint;
        return Hypot(point.X - probe.X, point.Y - probe.Y);
    }

    private static double Hypot(double dx, double dy) => Math.Sqrt((dx * dx) + (dy * dy));
}
