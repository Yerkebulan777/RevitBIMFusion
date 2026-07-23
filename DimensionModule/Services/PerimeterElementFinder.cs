using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра двухпроходной схемой:
/// 1) convex hull граней → грубая оболочка;
/// 2) фильтр стен в полосе оболочки (отсекает глубокую внутренность);
/// 3) concave hull по чистому оболочечному слою → настоящий вогнутый периметр
///    (балконы/L-углы, без зигзага от внутренних стен);
/// элемент периметрный, если его грань/контур лежит на ребре concave hull (допуск <see cref="EdgeMatchMm"/>).</summary>
public static class PerimeterElementFinder
{
    private const double EdgeMatchMm = 300.0;
    private const double ShellBandMm = 500.0;
    private const double CornerMergeMm = 150.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<XYZ> hullInput = ExtractElementLocations(elements, out List<(Element Element, IList<XYZ> Polyline)> curves, out List<(Element Element, List<XYZ> Corners)> columns);

        List<Element> perimeter = [];

        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);
        double shellBand = UnitManager.MmToFoot(ShellBandMm);
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);

        // Шаг 1: convex hull — грубая внешняя оболочка. Стабилен, не зигзагает.
        List<XYZ> convex = ConcaveHullHelper.BuildConvex2D(hullInput);
        if (convex.Count < 3)
        {
            List<Element> fallback = [.. curves.Select(c => c.Element), .. columns.Select(c => c.Element)];
            logger?.LogInformation("Perimeter elements: {Perimeter} (fallback, degenerate convex < 3), curves {Curves}, columns {Columns}, hull input {HullPoints}", fallback.Count, curves.Count, columns.Count, hullInput.Count);
            return fallback;
        }

        // Шаг 2: оставить только точки в полосе оболочки (грань у периметра).
        // Глубокая внутренность отбрасывается; фасад во вогнутостях (балконы/L) остаётся,
        // т.к. тоже близко к оболочке. Это убирает мусор, на котором concave зигзагал.
        List<XYZ> shellLayer = [];
        foreach (XYZ p in hullInput)
        {
            if (ConcaveHullHelper.DistanceToBoundary2D(p, convex) <= shellBand)
            {
                shellLayer.Add(p);
            }
        }

        if (shellLayer.Count < 3)
        {
            shellLayer = hullInput;
        }

        // Шаг 3: concave hull по чистому оболочечному слою → вогнутый периметр с балконами/L.
        List<XYZ> hull = ConcaveHullHelper.Build2D(shellLayer, mergeTolerance);
        if (hull.Count < 3)
        {
            hull = convex;
        }

        int curveMatched = 0;
        foreach ((Element element, IList<XYZ> polyline) in curves)
        {
            if (ConcaveHullHelper.SegmentOnBoundary2D(polyline[0], polyline[^1], hull, edgeTolerance))
            {
                perimeter.Add(element);
                curveMatched++;
            }
        }

        int columnMatched = 0;
        foreach ((Element element, List<XYZ> corners) in columns)
        {
            if (IsFootprintOnBoundary(corners, hull, edgeTolerance))
            {
                perimeter.Add(element);
                columnMatched++;
            }
        }

        logger?.LogInformation(
            "Perimeter elements: {Perimeter} ({CurveMatched}/{Curves} curves, {ColumnMatched}/{Columns} columns), convex {Convex}, shell layer {Shell}, hull {HullVertices}, hull input {HullPoints}",
            perimeter.Count, curveMatched, curves.Count, columnMatched, columns.Count, convex.Count, shellLayer.Count, hull.Count, hullInput.Count);

        return perimeter;
    }

    private static List<XYZ> ExtractElementLocations(FilteredElementCollector elements, out List<(Element Element, IList<XYZ> Polyline)> curves, out List<(Element Element, List<XYZ> Corners)> columns)
    {
        curves = [];
        columns = [];

        var hullInput = new List<XYZ>(1000);

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve:
                    // ponytail: hull по НАРУЖНОЙ грани (WallExteriorGeometry), не по оси.
                    // Оси внутренних стен/room separation внутри здания убивают вогнутость
                    // concave hull (AllPointsOnLeft) → контур сворачивается в треугольник.
                    if (element is Wall wall && WallExteriorGeometry.TryGetOuterFaceSegment(wall, out XYZ outerStart, out XYZ outerEnd, out _))
                    {
                        curves.Add((element, [outerStart, outerEnd]));
                        hullInput.Add(outerStart);
                        hullInput.Add(outerEnd);
                    }
                    else if (element is FamilyInstance)
                    {
                        // Каркас/фрейминг: ось (нет HostObjectUtils.GetSideFaces для балок).
                        XYZ fStart = locationCurve.Curve.GetEndPoint(0);
                        XYZ fEnd = locationCurve.Curve.GetEndPoint(1);
                        curves.Add((element, [fStart, fEnd]));
                        hullInput.Add(fStart);
                        hullInput.Add(fEnd);
                    }
                    else
                    {
                        // Room separation — доп. точки контура, но НЕ размечается (AGENTS.md).
                        hullInput.Add(locationCurve.Curve.GetEndPoint(0));
                        hullInput.Add(locationCurve.Curve.GetEndPoint(1));
                    }

                    break;

                case LocationPoint:
                    // Колонна — 4 угла bbox (footprint): центральная точка теряет угловые колонны.
                    if (TryGetPlanFootprintCorners(element, out List<XYZ> corners))
                    {
                        columns.Add((element, corners));
                        hullInput.AddRange(corners);
                    }

                    break;
            }
        }

        return hullInput;
    }


    /// <summary>Центроид осей/точек элементов — для направления линии размера в <see cref="DimensionService"/>.</summary>
    public static XYZ ComputeBuildingCentroid(FilteredElementCollector elements)
    {
        var mids = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                // ponytail: room separation (LocationCurve, не Wall/FamilyInstance) исключён —
                // иначе внутренние линии уводят центроид от центра здания.
                case LocationCurve locationCurve when element is Wall or FamilyInstance:
                    mids.Add(locationCurve.Curve.Evaluate(0.5, true));
                    break;

                case LocationPoint locationPoint:
                    mids.Add(locationPoint.Point);
                    break;
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }

    private static bool TryGetPlanFootprintCorners(Element element, out List<XYZ> corners)
    {
        corners = [];

        if (element is not FamilyInstance familyInstance || familyInstance.Location is not LocationPoint)
        {
            return false;
        }

        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);
        if (bbox is null)
        {
            return false;
        }

        double z = bbox.Min.Z;
        corners.Add(new XYZ(bbox.Min.X, bbox.Min.Y, z));
        corners.Add(new XYZ(bbox.Max.X, bbox.Min.Y, z));
        corners.Add(new XYZ(bbox.Max.X, bbox.Max.Y, z));
        corners.Add(new XYZ(bbox.Min.X, bbox.Max.Y, z));
        return true;
    }

    private static bool IsFootprintOnBoundary(IReadOnlyList<XYZ> corners, IReadOnlyList<XYZ> hull, double edgeTolerance)
    {
        for (int i = 0; i < corners.Count; i++)
        {
            XYZ start = corners[i];
            XYZ end = corners[(i + 1) % corners.Count];

            if (ConcaveHullHelper.SegmentOnBoundary2D(start, end, hull, edgeTolerance))
            {
                return true;
            }
        }

        return false;
    }
}
