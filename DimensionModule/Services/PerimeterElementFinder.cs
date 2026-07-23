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
            logger?.LogInformation("Perimeter elements: {Perimeter} (fallback, degenerate hull < 3 vertices), hull input points {HullPoints}", fallback.Count, hullInput.Count);
            return fallback;
        }

        foreach ((Element element, IList<XYZ> polyline) in curves)
        {
            for (int idx = 0; idx < polyline.Count - 1; idx++)
            {
                if (ConcaveHullHelper.SegmentOnBoundary2D(polyline[idx], polyline[idx + 1], hull, edgeTolerance))
                {
                    perimeter.Add(element);
                    break;
                }
            }
        }

        foreach ((Element element, XYZ point) in points)
        {
            if (ConcaveHullHelper.DistanceToBoundary2D(point, hull) < edgeTolerance)
            {
                perimeter.Add(element);
            }
        }

        logger?.LogInformation("Perimeter elements: {Perimeter}, hull vertices {HullVertices}", perimeter.Count, hull.Count);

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
                    // ponytail: для стены hull и проверка периметра — по НАРУЖНОЙ грани
                    // (WallExteriorGeometry), не по оси. Осевая линия проходит внутри здания,
                    // контур «сжимается» и SegmentOnBoundary2D не набирает minOverlap (15%).
                    IList<XYZ> polyline;
                    if (element is Wall wall && WallExteriorGeometry.TryGetOuterFaceSegment(wall, out XYZ outerStart, out XYZ outerEnd, out XYZ outerMid))
                    {
                        polyline = [outerStart, outerMid, outerEnd];
                    }
                    else
                    {
                        XYZ end = locationCurve.Curve.GetEndPoint(1);
                        XYZ start = locationCurve.Curve.GetEndPoint(0);
                        XYZ mid = locationCurve.Curve.Evaluate(0.5, true);
                        polyline = [start, mid, end];
                    }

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
