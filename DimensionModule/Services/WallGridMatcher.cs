using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Подбирает стены, идущие параллельно заданной оси (Grid) и лежащие в пределах допуска от неё.</summary>
public static class WallGridMatcher
{
    public static List<Wall> Find(IList<Wall> walls, Grid grid, double maxDist, ILogger? logger = null)
    {
        List<Wall> result = [];
        if (grid.Curve is not Line gl)
        {
            logger?.LogDebug("Grid '{Name}' is not linear — skipped", grid.Name);
            return result;
        }

        XYZ gDir = gl.Direction.Normalize();
        XYZ gOrigin = gl.GetEndPoint(0);
        int nonLinear = 0;
        int nonParallel = 0;
        int parallel = 0;
        double? closestParallelDistance = null;
        ElementId? closestParallelWallId = null;

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                nonLinear++;
                continue;
            }

            XYZ wDir = wl.Direction.Normalize();
            if (!VectorHelper.IsParallel(wDir, gDir))
            {
                nonParallel++;
                continue;
            }
            parallel++;

            XYZ wMid = wl.Evaluate(0.5, true);
            double distance = VectorHelper.DistanceToLine(wMid, gOrigin, gDir);
            if (!closestParallelDistance.HasValue || distance < closestParallelDistance.Value)
            {
                closestParallelDistance = distance;
                closestParallelWallId = wall.Id;
            }

            if (distance <= maxDist)
            {
                result.Add(wall);
            }
        }

        if (result.Count > 0)
        {
            logger?.LogDebug("Grid '{Name}': {Matched}/{Parallel} parallel walls within tolerance", grid.Name, result.Count, parallel);
            return result;
        }

        if (parallel == 0)
        {
            logger?.LogInformation(
                "Grid '{Name}': no parallel walls (total {Total}, non-linear {NonLinear}, non-parallel {NonParallel})",
                grid.Name,
                walls.Count,
                nonLinear,
                nonParallel);
            return result;
        }

        logger?.LogInformation(
            "Grid '{Name}': parallel walls found, but all farther than tolerance {ToleranceMm:F0} mm (closest wall {WallId}, distance {DistanceMm:F0} mm)",
            grid.Name,
            UnitManager.FootToMm(maxDist, 0),
            closestParallelWallId?.ToString() ?? "n/a",
            UnitManager.FootToMm(closestParallelDistance ?? 0, 0));
        return result;
    }
}
