using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Находит крайние оси: min/max проекции на перпендикуляр для каждого кластера направлений.</summary>
public static class ExtremeGridFinder
{
    public static List<Grid> Find(IList<Grid> grids)
    {
        List<List<Grid>> clusters = GridDirectionClusterer.Cluster(grids);
        List<Grid> result = [];

        foreach (List<Grid> cluster in clusters)
        {
            if (cluster.Count == 0)
            {
                continue;
            }

            if (cluster.Count == 1)
            { result.Add(cluster[0]); continue; }

            XYZ dir = VectorHelper.CanonicalGridDirection(((Line)cluster[0].Curve).Direction);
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
