using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра: concave hull (k-NN) по НАРУЖНЫМ граням стен
/// и углам контура колонн (+ доп. точки room separation); элемент периметрный, если его грань
/// или контур лежит на ребре hull (допуск <see cref="EdgeMatchMm"/>).</summary>
public static class PerimeterElementFinder
{
    private const double EdgeMatchMm = 300.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<XYZ> hullInput = ExtractElementLocations(elements, out List<(Element Element, IList<XYZ> Polyline)> curves, out List<(Element Element, List<XYZ> Corners)> columns);

        List<Element> perimeter = [];

        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        // ponytail: CONVEX hull вместо concave. Concave hull на замусоренном входе (грани
        // внутренних стен тоже внутри здания) давал зигзаг из ~159 вершин → матч ловил
        // почти все стены. Convex hull: любая внутренняя точка строго внутри, наружная —
        // на границе → внутренние стены отбрасываются автоматически, для любой формы здания.
        List<XYZ> hull = ConcaveHullHelper.BuildConvex2D(hullInput);

        // ponytail: страховка вырожденного hull (Count<3). Без неё DistanceToBoundary2D
        // возвращает MaxValue и периметр пустой. Берём все элементы, что дали геометрию.
        if (hull.Count < 3)
        {
            List<Element> fallback = [.. curves.Select(c => c.Element), .. columns.Select(c => c.Element)];
            logger?.LogInformation("Perimeter elements: {Perimeter} (fallback, degenerate hull < 3), curves {Curves}, columns {Columns}, hull input {HullPoints}", fallback.Count, curves.Count, columns.Count, hullInput.Count);
            return fallback;
        }

        int curveMatched = 0;
        foreach ((Element element, IList<XYZ> polyline) in curves)
        {
            // Полный отрезок грани одним сегментом: параллельность + DistanceToLine ≤ tol
            // уже отсекают не-периметр; overlap проверяется абсолютным порогом (toleranceFt).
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
            "Perimeter elements: {Perimeter} ({CurveMatched}/{Curves} curves, {ColumnMatched}/{Columns} columns), hull vertices {HullVertices}, hull input {HullPoints}",
            perimeter.Count, curveMatched, curves.Count, columnMatched, columns.Count, hull.Count, hullInput.Count);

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
