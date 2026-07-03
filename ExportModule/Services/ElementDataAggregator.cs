using System.Text;

namespace ExportModule.Services;

/// <summary>Группирует и форматирует агрегированный снимок элементов модели.
/// Не зависит от Revit API — вся логика проверяется юнит-тестами без Revit-процесса.</summary>
public static class ElementDataAggregator
{
    public sealed record ElementSummary(string Category, string Type, IReadOnlyCollection<string> ParameterNames);

    public sealed class CategoryTypeGroup(string category, string type)
    {
        public string Category { get; } = category;
        public string Type { get; } = type;
        public int Count { get; set; }
        public HashSet<string> ParameterNames { get; init; } = [];
    }

    public static List<CategoryTypeGroup> GroupByCategoryAndType(IReadOnlyList<ElementSummary> summaries)
    {
        var groups = new Dictionary<(string Category, string Type), CategoryTypeGroup>();

        foreach (ElementSummary summary in summaries)
        {
            (string Category, string Type) key = (summary.Category, summary.Type);
            if (!groups.TryGetValue(key, out CategoryTypeGroup? group))
            {
                group = new CategoryTypeGroup(summary.Category, summary.Type);
                groups[key] = group;
            }

            group.Count++;
            foreach (string paramName in summary.ParameterNames)
            {
                _ = group.ParameterNames.Add(paramName);
            }
        }

        return [.. groups.Values.OrderByDescending(g => g.Count)];
    }

    public static string BuildMarkdown(string revitFileName, DateTime exportTimeUtc, IReadOnlyList<CategoryTypeGroup> groups, int totalElements)
    {
        var sb = new StringBuilder();
        _ = sb.AppendLine("# Element Data Export");
        _ = sb.AppendLine();
        _ = sb.AppendLine($"- export_time: {exportTimeUtc:O}");
        _ = sb.AppendLine($"- revit_file: {revitFileName}");
        _ = sb.AppendLine($"- total_elements: {totalElements}");
        _ = sb.AppendLine();
        _ = sb.AppendLine("| category | type | count | parameters |");
        _ = sb.AppendLine("|---|---|---|---|");

        foreach (CategoryTypeGroup group in groups)
        {
            // ponytail: category/type/parameter names with a literal "|" would break the table;
            // Revit element names practically never contain one, not escaping.
            string parameters = string.Join(", ", group.ParameterNames.OrderBy(p => p, StringComparer.Ordinal));
            _ = sb.AppendLine($"| {group.Category} | {group.Type} | {group.Count} | {parameters} |");
        }

        return sb.ToString();
    }
}
