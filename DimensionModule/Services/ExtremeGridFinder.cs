using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace DimensionModule.Services;

/// <summary>Находит крайние оси: min/max проекции на перпендикуляр для каждого кластера направлений.</summary>
public static class ExtremeGridFinder
{
    public static List<Grid> Find(IList<Grid> grids, ILogger? logger = null)
    {
        List<(XYZ Direction, List<Grid> Grids)> clusters = GridDirectionClusterer.Cluster(grids, logger);
        List<Grid> result = [];

        foreach (var (dir, cluster) in clusters)
        {
            if (cluster.Count == 1)
            { result.Add(cluster[0]); continue; }

            var perp = new XYZ(-dir.Y, dir.X, 0);

            var ordered = cluster
                .Select(g => (Grid: g, Proj: ((Line)g.Curve).GetEndPoint(0).DotProduct(perp)))
                .OrderBy(e => e.Proj).ToList();

            result.Add(ordered[0].Grid);
            result.Add(ordered[^1].Grid);
            logger?.LogDebug("Cluster [{X:F2},{Y:F2}]: {Count} grids → 2 extremes", dir.X, dir.Y, cluster.Count);
        }

        logger?.LogInformation("Selected {Out} extreme grids from {In}", result.Count, grids.Count);
        return result;
    }
}
