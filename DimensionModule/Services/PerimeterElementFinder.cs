using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра: concave hull (k-NN) по точкам Location
/// (концы/тесселяция оси), колонн и room separation; элемент периметрный, если ось или точка
/// лежит на ребре hull (допуск <see cref="EdgeMatchMm"/>).</summary>
public static class PerimeterElementFinder
{
    private const double CornerMergeMm = 150.0;
    private const double EdgeMatchMm = 300.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<XYZ> hullInput = ExtractElementLocations(elements, out List<(Element Element, XYZ Point)> points, out List<(Element Element, IList<XYZ> Polyline)> curves);

        List<Element> perimeter = [];

        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);

        List<XYZ> hull = ConcaveHullHelper.Build2D(hullInput, mergeTolerance);

        // ponytail: страховка вырожденного hull (hull.Count < 3). Без неё DistanceToBoundary2D
        // возвращает MaxValue и периметр пустой. Берём все элементы, что дали геометрию.
        if (hull.Count < 3)
        {
            List<Element> fallback = [.. curves.Select(c => c.Element), .. points.Select(p => p.Element)];
            logger?.LogInformation("Perimeter elements: {Perimeter} (fallback, degenerate hull < 3 vertices), curves {Curves}, points {Points}, hull input {HullPoints}", fallback.Count, curves.Count, points.Count, hullInput.Count);
            return fallback;
        }

        int curveMatched = 0;
        foreach ((Element element, IList<XYZ> polyline) in curves)
        {
            // Полный отрезок [start,end] одним сегментом; polyline.Count==2 после ExtractElementLocations.
            if (ConcaveHullHelper.SegmentOnBoundary2D(polyline[0], polyline[^1], hull, edgeTolerance))
            {
                perimeter.Add(element);
                curveMatched++;
            }
        }

        int pointMatched = 0;
        foreach ((Element element, XYZ point) in points)
        {
            if (ConcaveHullHelper.DistanceToBoundary2D(point, hull) < edgeTolerance)
            {
                perimeter.Add(element);
                pointMatched++;
            }
        }

        logger?.LogInformation(
            "Perimeter elements: {Perimeter} ({CurveMatched}/{Curves} curves, {PointMatched}/{Points} points), hull vertices {HullVertices}, hull input {HullPoints}",
            perimeter.Count, curveMatched, curves.Count, pointMatched, points.Count, hull.Count, hullInput.Count);

        return perimeter;
    }

    private static List<XYZ> ExtractElementLocations(FilteredElementCollector elements, out List<(Element Element, XYZ Point)> points, out List<(Element Element, IList<XYZ> Polyline)> curves)
    {
        points = [];
        curves = [];

        var hullInput = new List<XYZ>(1000);

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve:
                    // ponytail: hull и проверка периметра по ОСИ стены (Location.Curve).
                    // Концы оси для hull; полный отрезок [start,end] — одним сегментом
                    // в SegmentOnBoundary2D, без резки на [start,mid],[mid,end] (резка
                    // искусственно дробила overlap и роняла матчи на коротких стенах).
                    XYZ start = locationCurve.Curve.GetEndPoint(0);
                    XYZ end = locationCurve.Curve.GetEndPoint(1);
                    IList<XYZ> polyline = [start, end];
                    curves.Add((element, polyline));
                    hullInput.Add(start);
                    hullInput.Add(end);
                    break;

                case LocationPoint locationPoint:
                    XYZ point = locationPoint.Point;
                    points.Add((element, point));
                    hullInput.Add(point);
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
                case LocationCurve locationCurve:
                    mids.Add(locationCurve.Curve.Evaluate(0.5, true));
                    break;

                case LocationPoint locationPoint:
                    mids.Add(locationPoint.Point);
                    break;
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }


}
