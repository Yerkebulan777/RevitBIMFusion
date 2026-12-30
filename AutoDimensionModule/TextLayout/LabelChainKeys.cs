using System.Globalization;

namespace AutoDimensionModule.TextLayout;

// Устойчивый ключ цепочки и порядок подписей вдоль линии: к размерам рамок и порогам отношения не имеет.
internal static class LabelChainKeys
{
    internal static int[] OrderByAlong(IReadOnlyList<LabelPoint> centers, LabelPoint along) =>
        [.. Enumerable.Range(0, centers.Count)
            .OrderBy(index => centers[index].Dot(along))
            .ThenBy(index => centers[index].X)
            .ThenBy(index => centers[index].Y)
            .ThenBy(index => index)];

    internal static string BuildFromSource(string sourceUniqueId, LabelPoint along, IReadOnlyList<LabelPoint> centers)
        => BuildFromSource(sourceUniqueId, along, centers, OrderByAlong(centers, along));

    internal static string BuildFromSource(
        string sourceUniqueId,
        LabelPoint along,
        IReadOnlyList<LabelPoint> centers,
        IReadOnlyList<int> order)
    {
        LabelPoint first = centers[order[0]];
        LabelPoint last = centers[order[^1]];
        return string.Join(":",
            sourceUniqueId,
            along.X.ToString("G17", CultureInfo.InvariantCulture),
            along.Y.ToString("G17", CultureInfo.InvariantCulture),
            first.X.ToString("G17", CultureInfo.InvariantCulture),
            first.Y.ToString("G17", CultureInfo.InvariantCulture),
            last.X.ToString("G17", CultureInfo.InvariantCulture),
            last.Y.ToString("G17", CultureInfo.InvariantCulture),
            order.Count.ToString(CultureInfo.InvariantCulture));
    }
}
