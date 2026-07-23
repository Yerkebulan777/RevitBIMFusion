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
        List<(Element Element, IList<XYZ> Polyline)> curves = [];
        List<(Element Element, XYZ Point)> points = [];
        var hullInput = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve:
                    IList<XYZ> polyline = GetCurvePolyline(locationCurve.Curve);
                    if (polyline.Count < 2)
                    {
                        break;
                    }

                    hullInput.AddRange(polyline);

                    if (element is Wall or FamilyInstance)
                    {
                        curves.Add((element, polyline));
                    }

                    break;

                case LocationPoint locationPoint:
                    XYZ point = locationPoint.Point;
                    points.Add((element, point));
                    hullInput.Add(point);
                    break;
            }
        }

        if (curves.Count == 0 && points.Count == 0 && hullInput.Count == 0)
        {
            logger?.LogInformation("Perimeter element finder: no hull input or perimeter candidates");
            return [];
        }

        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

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

    private static IList<XYZ> GetCurvePolyline(Curve curve) =>
        curve is Line line
            ? [line.GetEndPoint(0), line.GetEndPoint(1)]
            : curve.Tessellate();

    private static bool PolylineOnBoundary(IList<XYZ> polyline, IReadOnlyList<XYZ> hull, double edgeTolerance)
    {
        for (int i = 0; i < polyline.Count - 1; i++)
        {
            if (ConcaveHullHelper.SegmentOnBoundary2D(polyline[i], polyline[i + 1], hull, edgeTolerance))
            {
                return true;
            }
        }

        return false;
    }
}
