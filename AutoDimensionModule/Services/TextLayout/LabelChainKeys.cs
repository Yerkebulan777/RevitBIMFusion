using System.Globalization;
using System.Linq;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelChainKeys
{
    internal static int[] OrderByAlong(IReadOnlyList<LabelPoint> centers, LabelPoint along) =>
        [.. Enumerable.Range(0, centers.Count)
            .OrderBy(index => centers[index].Dot(along))
            .ThenBy(index => centers[index].X)
            .ThenBy(index => centers[index].Y)
            .ThenBy(index => index)];

    internal static string FromSource(string sourceUniqueId, LabelPoint along, IReadOnlyList<LabelPoint> centers)
    {
        int[] order = OrderByAlong(centers, along);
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
            order.Length.ToString(CultureInfo.InvariantCulture));
    }
}
