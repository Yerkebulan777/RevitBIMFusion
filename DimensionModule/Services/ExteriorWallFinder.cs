using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра: concave hull (k-NN) по углам наружных граней
/// и дополнительным точкам (room separation); стена периметрная, если её грань на ребре hull.</summary>
public static class ExteriorWallFinder
{
    private const double CornerMergeMm = 150.0;

    private const double EdgeMatchMm = 200.0;

    public static List<Wall> FindPerimeterWalls(
        IReadOnlyList<Wall> walls,
        IReadOnlyList<XYZ>? additionalHullPoints = null,
        ILogger? logger = null)
    {
        List<(Wall Wall, XYZ OuterStart, XYZ OuterEnd)> linear = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is LocationCurve lc && lc.Curve is Line line)
            {
                XYZ orient = wall.Orientation;
                if (!orient.IsZeroLength())
                {
                    XYZ offset = orient * (wall.Width * 0.5);
                    XYZ outerStart = line.GetEndPoint(0) + offset;
                    XYZ outerEnd = line.GetEndPoint(1) + offset;
                    linear.Add((wall, outerStart, outerEnd));
                }
            }
        }

        if (linear.Count == 0)
        {
            logger?.LogInformation("Exterior wall finder: no linear walls");
            return [];
        }

        var corners = new List<XYZ>(linear.Count * 2);
        foreach ((_, XYZ outerStart, XYZ outerEnd) in linear)
        {
            corners.Add(outerStart);
            corners.Add(outerEnd);
        }

        if (additionalHullPoints is { Count: > 0 })
        {
            corners.AddRange(additionalHullPoints);
        }

        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        List<XYZ> hull = ConcaveHullHelper.Build2D(corners, mergeTolerance);

        List<Wall> perimeter = [];

        if (hull.Count < 3)
        {
            foreach ((Wall wall, _, _) in linear)
            {
                perimeter.Add(wall);
            }
        }
        else
        {
            foreach ((Wall wall, XYZ outerStart, XYZ outerEnd) in linear)
            {
                if (ConcaveHullHelper.SegmentOnBoundary2D(outerStart, outerEnd, hull, edgeTolerance))
                {
                    perimeter.Add(wall);
                }
            }
        }

        logger?.LogInformation(
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out), hull vertices {HullVertices}, hull input points {HullPoints}",
            perimeter.Count,
            linear.Count,
            linear.Count - perimeter.Count,
            hull.Count,
            corners.Count);

        return perimeter;
    }

    /// <summary>Центроид осей стен — для направления линии размера в <see cref="DimensionService"/>.</summary>
    public static XYZ ComputeBuildingCentroid(IReadOnlyList<Wall> walls)
    {
        var mids = new List<XYZ>();

        foreach (Wall wall in walls)
        {
            if (wall.Location is LocationCurve lc)
            {
                mids.Add(lc.Curve.Evaluate(0.5, true));
            }
        }

        return mids.Count == 0 ? XYZ.Zero : VectorHelper.CalculateCentroid(mids);
    }
}
