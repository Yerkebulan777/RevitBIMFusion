using System.Text.RegularExpressions;

namespace ClashWorksModule.Core;

internal sealed record ClashListLevel(string Label, double Elevation)
{
    public static ClashListLevel Unassigned { get; } = new("Без уровня", double.PositiveInfinity);

    public bool IsUnassigned => double.IsPositiveInfinity(Elevation);

    public static int Compare(ClashListLevel left, ClashListLevel right)
    {
        int elevation = left.Elevation.CompareTo(right.Elevation);
        return elevation != 0 ? elevation : StringComparer.CurrentCulture.Compare(left.Label, right.Label);
    }
}

internal sealed record ClashListPlacement(ClashListLevel Level, string GroupName)
{
    private static readonly Regex _section = new(@"(?<![\p{L}\p{Nd}])(?:ОВ|ВК|АР|КЖ|КР|OV|VK|AR|KZh|KJ|KR)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static ClashListPlacement Pending { get; } = new(new ClashListLevel("", double.PositiveInfinity), "");
    public static ClashListPlacement Missing { get; } = new(ClashListLevel.Unassigned, "Элемент не найден");

    public ClashListLevel GroupLevel { get; init; } = Level;

    // Stored once for sorting; a `with` that changes GroupName would leave it stale (none does).
    public string GroupSortName { get; } = GroupName.ToUpperInvariant();

    public static void AssignGroupLevels(IReadOnlyList<ClashIssue> issues, Func<ClashIssue, bool> isListed)
    {
        var lowestByGroup = new Dictionary<string, ClashListLevel>(StringComparer.Ordinal);
        foreach (ClashIssue issue in issues)
        {
            if (!isListed(issue))
            {
                continue;
            }

            string key = issue.ListPlacement.GroupSortName;
            ClashListLevel level = issue.ListPlacement.Level;
            if (!lowestByGroup.TryGetValue(key, out ClashListLevel? current) || ClashListLevel.Compare(level, current) < 0)
            {
                lowestByGroup[key] = level;
            }
        }

        foreach (ClashIssue issue in issues)
        {
            if (!isListed(issue))
            {
                continue;
            }

            ClashListLevel groupLevel = lowestByGroup[issue.ListPlacement.GroupSortName];
            if (issue.ListPlacement.GroupLevel != groupLevel)
            {
                issue.ListPlacement = issue.ListPlacement with { GroupLevel = groupLevel };
            }
        }
    }

    public static bool? GroupBySystem(string modelName)
    {
        string? section = null;
        foreach (Match match in _section.Matches(modelName))
        {
            string matched = match.Value.ToUpperInvariant() switch
            {
                "OV" => "ОВ",
                "VK" => "ВК",
                "AR" => "АР",
                "KZH" or "KJ" => "КЖ",
                "KR" => "КР",
                var name => name,
            };
            if (section is not null && section != matched)
            {
                return null;
            }
            section = matched;
        }

        return section is null ? null : section is "ОВ" or "ВК";
    }

    public static string GroupLabel(bool? bySystem, string? systemName, string elementName, long id)
    {
        string? system = string.IsNullOrWhiteSpace(systemName) ? null : systemName!.Trim();
        if (bySystem ?? (system is not null))
        {
            return system is null ? "Без системы" : $"Система: {system}";
        }
        return $"{elementName} · ID {id}";
    }
}
