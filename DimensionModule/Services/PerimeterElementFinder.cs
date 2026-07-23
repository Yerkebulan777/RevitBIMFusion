using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит элементы наружного периметра: concave hull (k-NN) по углам наружных граней
/// линейных элементов, углам колонн и дополнительным точкам (room separation);
/// элемент периметрный, если его грань или контур лежит на ребре hull.</summary>
public static class PerimeterElementFinder
{
    private const double CornerMergeMm = 150.0;
    private const double EdgeMatchMm = 300.0;

    public static List<Element> FindPerimeterElements(FilteredElementCollector elements, ILogger? logger = null)
    {
        List<(Element Element, XYZ OuterStart, XYZ OuterEnd)> linear = [];
        List<(Element Element, List<XYZ> Corners)> pointBased = [];

        var hullInput = new List<XYZ>();

        foreach (Element element in elements)
        {
            switch (element.Location)
            {
                case LocationCurve locationCurve:

                    if (TryGetLinearOuterSegment(element, out XYZ outerStart, out XYZ outerEnd))
                    {
                        linear.Add((element, outerStart, outerEnd));
                        hullInput.Add(outerStart);
                        hullInput.Add(outerEnd);
                    }
                    else if (element is not Wall and not FamilyInstance)
                    {
                        hullInput.Add(locationCurve.Curve.GetEndPoint(0));
                        hullInput.Add(locationCurve.Curve.GetEndPoint(1));
                    }

                    break;

                case LocationPoint:

                    if (TryGetPlanFootprintCorners(element, out List<XYZ> corners))
                    {
                        pointBased.Add((element, corners));
                        hullInput.AddRange(corners);
                    }

                    break;
            }
        }

        if (linear.Count == 0 && pointBased.Count == 0 && hullInput.Count == 0)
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
            foreach ((Element element, _, _) in linear)
            {
                perimeter.Add(element);
            }

            perimeter.AddRange(pointBased.Select(p => p.Element));
        }
        else
        {
            foreach ((Element element, XYZ outerStart, XYZ outerEnd) in linear)
            {
                if (ConcaveHullHelper.SegmentOnBoundary2D(outerStart, outerEnd, hull, edgeTolerance))
                {
                    perimeter.Add(element);
                }
            }

            foreach ((Element element, List<XYZ> corners) in pointBased)
            {
                if (IsFootprintOnBoundary(corners, hull, edgeTolerance))
                {
                    perimeter.Add(element);
                }
            }
        }

        logger?.LogInformation(
            "Perimeter elements: {Perimeter}/{Linear} linear + {PointBased} point-based on boundary ({Filtered} filtered out), hull vertices {HullVertices}, hull input points {HullPoints}",
            perimeter.Count,
            linear.Count,
            pointBased.Count,
            linear.Count + pointBased.Count - perimeter.Count,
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

    private static bool TryGetLinearOuterSegment(Element element, out XYZ outerStart, out XYZ outerEnd)
    {
        outerStart = XYZ.Zero;
        outerEnd = XYZ.Zero;

        if (element is Wall wall
            && wall.Location is LocationCurve wallCurve
            && wallCurve.Curve is Line wallLine)
        {
            XYZ orient = wall.Orientation;
            if (orient.IsZeroLength())
            {
                return false;
            }

            XYZ offset = orient * (wall.Width * 0.5);
            outerStart = wallLine.GetEndPoint(0) + offset;
            outerEnd = wallLine.GetEndPoint(1) + offset;
            return true;
        }

        if (element is FamilyInstance familyInstance
            && familyInstance.Location is LocationCurve familyCurve
            && familyCurve.Curve is Line familyLine)
        {
            XYZ direction = familyLine.Direction;
            XYZ perpendicular = new(-direction.Y, direction.X, 0);
            if (perpendicular.IsZeroLength())
            {
                return false;
            }

            perpendicular = perpendicular.Normalize();
            double halfWidth = GetPlanHalfWidth(familyInstance, perpendicular);
            outerStart = familyLine.GetEndPoint(0) + (perpendicular * halfWidth);
            outerEnd = familyLine.GetEndPoint(1) + (perpendicular * halfWidth);
            return true;
        }

        return false;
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

    private static double GetPlanHalfWidth(FamilyInstance familyInstance, XYZ perpendicular)
    {
        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);
        if (bbox is null)
        {
            return 0;
        }

        XYZ[] corners =
        [
            bbox.Min,
            bbox.Max,
            new(bbox.Min.X, bbox.Max.Y, bbox.Min.Z),
            new(bbox.Max.X, bbox.Min.Y, bbox.Min.Z),
        ];

        double min = corners.Min(corner => corner.DotProduct(perpendicular));
        double max = corners.Max(corner => corner.DotProduct(perpendicular));
        return (max - min) * 0.5;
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
