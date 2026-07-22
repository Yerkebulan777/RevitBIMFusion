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
        int parallel = 0;

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ wDir = wl.Direction.Normalize();
            if (!VectorHelper.IsParallel(wDir, gDir))
            {
                continue;
            }
            parallel++;

            XYZ wMid = wl.Evaluate(0.5, true);
            if (VectorHelper.DistanceToLine(wMid, gOrigin, gDir) <= maxDist)
            {
                result.Add(wall);
            }
        }

        logger?.LogDebug("Grid '{Name}': {Matched}/{Parallel} parallel walls within tolerance", grid.Name, result.Count, parallel);
        return result;
    }
}
