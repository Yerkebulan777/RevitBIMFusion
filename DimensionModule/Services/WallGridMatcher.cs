using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Подбирает стены, идущие параллельно заданной оси (Grid) и лежащие в пределах допуска от неё.</summary>
public static class WallGridMatcher
{
    public static List<Wall> Find(IList<Wall> walls, Grid grid, double maxDist)
    {
        List<Wall> result = [];
        if (grid.Curve is not Line gl)
        {
            return result;
        }

        XYZ gDir = gl.Direction.Normalize();
        XYZ gOrigin = gl.GetEndPoint(0);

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

            XYZ wMid = wl.Evaluate(0.5, true);
            if (VectorHelper.DistanceToLine(wMid, gOrigin, gDir) <= maxDist)
            {
                result.Add(wall);
            }
        }
        return result;
    }
}
