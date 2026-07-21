using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Группирует прямые оси по направлению (кластеризация, без привязки к H/V вида).</summary>
public static class GridDirectionClusterer
{
    private const double AngleToleranceRad = 5.0 * Math.PI / 180.0;

    public static List<(XYZ Direction, List<Grid> Grids)> Cluster(IList<Grid> grids)
    {
        List<(XYZ Direction, List<Grid> Grids)> clusters = [];

        foreach (Grid grid in grids)
        {
            if (grid.Curve is not Line line)
            {
                continue;
            }

            XYZ dir = VectorHelper.CanonicalGridDirection(line.Direction);
            int index = clusters.FindIndex(c => c.Direction.AngleTo(dir) < AngleToleranceRad);

            if (index >= 0)
            {
                clusters[index].Grids.Add(grid);
            }
            else
            {
                clusters.Add((dir, [grid]));
            }
        }
        return clusters;
    }
}
