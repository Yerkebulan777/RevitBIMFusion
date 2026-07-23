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
        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        ExtractElementLocations(elements, out List<XYZ> hullInput, out List<(Element Element, XYZ Point)> points, out List<(Element Element, IList<XYZ> Polyline)> curves);

        List<XYZ> hull = ConcaveHullHelper.Build2D(hullInput, mergeTolerance);

        List<Element> perimeter = [];

        if (hull.Count < 3)
        {
            foreach ((Element element, _) in curves)
            {
                perimeter.Add(element);
            }

            perimeter.AddRange(points.Select(p => p.Element));
        }
        else
        {
            foreach ((Element element, IList<XYZ> polyline) in curves)
            {
                if (PolylineOnBoundary(polyline, hull, edgeTolerance))
                {
                    perimeter.Add(element);
                }
            }

            foreach ((Element element, XYZ point) in points)
            {
                if (ConcaveHullHelper.DistanceToBoundary2D(point, hull) <= edgeTolerance)
                {
                    perimeter.Add(element);
                }
            }
        }

        logger?.LogInformation(
            "Perimeter elements: {Perimeter}/{Curves} curve-based + {PointBased} point-based on boundary ({Filtered} filtered out), hull vertices {HullVertices}, hull input points {HullPoints}",
            perimeter.Count,
            curves.Count,
            points.Count,
            curves.Count + points.Count - perimeter.Count,
            hull.Count,
            hullInput.Count);

        return perimeter;
    }

    private static void ExtractElementLocations(FilteredElementCollector elements, out List<XYZ> hullInput, out List<(Element Element, XYZ Point)> points, out List<(Element Element, IList<XYZ> Polyline)> curves)
    {
        hullInput = new List<XYZ>(1000);
        points = [];
        curves = [];
        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve:
                    XYZ end = locationCurve.Curve.GetEndPoint(1);
                    XYZ start = locationCurve.Curve.GetEndPoint(0);
                    XYZ mid = locationCurve.Curve.Evaluate(0.5, true);
                    IList<XYZ> polyline = [start, mid, end];
                    curves.Add((element, polyline));
                    hullInput.AddRange(polyline);
                    break;

                case LocationPoint locationPoint:
                    XYZ point = locationPoint.Point;
                    points.Add((element, point));
                    hullInput.Add(point);
                    break;
            }
        }
    }

    /// <summary>Центроид осей/точек элементов — для направления линии размера в <see cref="DimensionService"/>.</summary>
    public static XYZ ComputeBuildingCentroid(FilteredElementCollector elements)
    {
        var mids = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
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



    private static bool PolylineOnBoundary(IList<XYZ> polyline, IReadOnlyList<XYZ> hull, double edgeTolerance)
    {
        for (int idx = 0; idx < polyline.Count - 1; idx++)
        {
            if (ConcaveHullHelper.SegmentOnBoundary2D(polyline[idx], polyline[idx + 1], hull, edgeTolerance))
            {
                return true;
            }
        }

        return false;
    }
}
