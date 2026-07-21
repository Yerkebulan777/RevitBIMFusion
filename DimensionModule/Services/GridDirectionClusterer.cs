using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Группирует прямые оси по направлению (кластеризация, без привязки к H/V вида).</summary>
public static class GridDirectionClusterer
{
    private const double AngleToleranceRad = 5.0 * Math.PI / 180.0;

    public static List<List<Grid>> Cluster(IList<Grid> grids)
    {
        var linear = grids.Where(g => g.Curve is Line).ToList();
        List<List<Grid>> clusters = [];

        foreach (Grid grid in linear)
        {
            XYZ dir = VectorHelper.CanonicalGridDirection(((Line)grid.Curve).Direction);
            List<Grid>? match = clusters.FirstOrDefault(c =>
                VectorHelper.CanonicalGridDirection(((Line)c[0].Curve).Direction).AngleTo(dir) < AngleToleranceRad);

            if (match is not null)
            {
                match.Add(grid);
            }
            else
            {
                clusters.Add([grid]);
            }
        }
        return clusters;
    }
}
