using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит стены наружного периметра здания: по внешним углам стен строится
/// concave hull (k-NN), стена считается периметрной, если её наружная грань лежит на ребре контура.</summary>
public static class ExteriorWallFinder
{
    private const double CornerMergeMm = 100.0;
    private const double EdgeMatchMm = 200.0;

    public static List<Wall> FindPerimeterWalls(IList<Wall> walls, ILogger? logger = null)
    {
        List<(Wall Wall, XYZ OuterStart, XYZ OuterEnd)> linear = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ orient = wall.Orientation;
            if (orient.IsZeroLength())
            {
                continue;
            }

            // WHY: наружная грань смещена от оси LocationCurve на половину толщины по Orientation.
            XYZ offset = orient * (wall.Width * 0.5);
            XYZ outerStart = wl.GetEndPoint(0) + offset;
            XYZ outerEnd = wl.GetEndPoint(1) + offset;
            linear.Add((wall, outerStart, outerEnd));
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

        double mergeTolerance = UnitManager.MmToFoot(CornerMergeMm);
        double edgeTolerance = UnitManager.MmToFoot(EdgeMatchMm);

        List<XYZ> hull = ConcaveHullHelper.Build2D(corners, mergeTolerance);

        List<Wall> perimeter = [];

        if (hull.Count < 3)
        {
            // WHY: вырожденный контур (линия/две точки) — все линейные стены считаем периметром.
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
            "Exterior walls: {Exterior}/{Total} on perimeter ({Interior} interior filtered out), hull vertices {HullVertices}",
            perimeter.Count,
            linear.Count,
            linear.Count - perimeter.Count,
            hull.Count);

        return perimeter;
    }
}
