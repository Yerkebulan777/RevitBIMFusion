using System.Text;

namespace AutoDimensionModule.Services;

// Одна строка на комнату вместо DBG на каждую IFC-кривую. Без Revit — покрыто тестами.
internal static class InvisibleBoundLog
{
    internal readonly record struct Hit(long Id, string Reason, int WidthMm, string? Group);

    public static string Summarize(IReadOnlyList<Hit> hits)
    {
        if (hits.Count == 0)
        {
            return string.Empty;
        }

        var byReason = new Dictionary<string, List<Hit>>(StringComparer.Ordinal);
        foreach (Hit hit in hits)
        {
            if (!byReason.TryGetValue(hit.Reason, out List<Hit>? list))
            {
                list = [];
                byReason[hit.Reason] = list;
            }

            list.Add(hit);
        }

        var parts = new List<string>(byReason.Count);
        foreach (string reason in byReason.Keys.OrderBy(ReasonRank).ThenBy(static reason => reason, StringComparer.Ordinal))
        {
            string group = FormatGroup(reason, byReason[reason]);
            parts.Add(group);
        }

        return string.Join("; ", parts);
    }

    private static string FormatGroup(string reason, List<Hit> hits)
    {
        var ids = new SortedSet<long>();
        int minWidth = int.MaxValue;
        int maxWidth = 0;
        var groups = new SortedSet<string>(StringComparer.Ordinal);

        foreach (Hit hit in hits)
        {
            if (hit.Id != -1)
            {
                _ = ids.Add(hit.Id);
            }

            if (hit.WidthMm > 0)
            {
                minWidth = Math.Min(minWidth, hit.WidthMm);
                maxWidth = Math.Max(maxWidth, hit.WidthMm);
            }

            if (!string.IsNullOrEmpty(hit.Group))
            {
                _ = groups.Add(hit.Group!);
            }
        }

        int count = reason == "no-id" ? hits.Count : ids.Count;
        var builder = new StringBuilder();
        _ = builder.Append(reason).Append(' ').Append(count);

        if (maxWidth > 0)
        {
            _ = builder.Append(' ');
            _ = minWidth == maxWidth
                ? builder.Append(minWidth)
                : builder.Append(minWidth).Append('-').Append(maxWidth);
            _ = builder.Append("mm");
        }

        if (groups.Count > 0)
        {
            string groupList = string.Join("/", groups);
            _ = builder.Append(' ').Append(groupList);
        }

        if (ids.Count > 0)
        {
            string idList = string.Join(", ", ids);
            _ = builder.Append(": ").Append(idList);
        }

        return builder.ToString();
    }

    private static int ReasonRank(string reason) => reason switch
    {
        "no-id" => 0,
        "missing" => 1,
        "sep" => 2,
        "hidden:hide" => 3,
        "hidden:cat" => 4,
        "hidden:workset" => 5,
        "hidden:view" => 6,
        _ => 9,
    };
}
