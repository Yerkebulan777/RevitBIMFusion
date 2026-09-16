using System.Globalization;
using System.Linq;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelChainKeys
{
    internal static string FromSource(string sourceUniqueId, LabelPoint along, IReadOnlyList<LabelPoint> centers)
    {
        LabelPoint[] ordered = [.. centers.OrderBy(center => center.Dot(along)).ThenBy(center => center.X).ThenBy(center => center.Y)];
        LabelPoint first = ordered[0];
        LabelPoint last = ordered[^1];
        return string.Join(":",
            sourceUniqueId,
            along.X.ToString("G17", CultureInfo.InvariantCulture),
            along.Y.ToString("G17", CultureInfo.InvariantCulture),
            first.X.ToString("G17", CultureInfo.InvariantCulture),
            first.Y.ToString("G17", CultureInfo.InvariantCulture),
            last.X.ToString("G17", CultureInfo.InvariantCulture),
            last.Y.ToString("G17", CultureInfo.InvariantCulture),
            ordered.Length.ToString(CultureInfo.InvariantCulture));
    }
}
