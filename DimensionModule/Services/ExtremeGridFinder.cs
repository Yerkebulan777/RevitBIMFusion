using Autodesk.Revit.DB;

namespace DimensionModule.Services;

/// <summary>Находит крайние оси: min/max проекции на перпендикуляр для каждого кластера направлений.</summary>
public static class ExtremeGridFinder
{
    public static List<Grid> Find(IList<Grid> grids)
    {
        List<(XYZ Direction, List<Grid> Grids)> clusters = GridDirectionClusterer.Cluster(grids);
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
        }
        return result;
    }
}
