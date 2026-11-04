using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using RevitUtils.Models;
using System.Text;

namespace DrawingExportModule.Services;

internal sealed class ElementDataExporter(ILogger logger)
{
    public void Export(Document doc, string modelFileName, string outputPath)
    {
        IReadOnlyList<SheetModel> sheets = [.. SheetModelHelper.GetSheetModels(doc)];

        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        ICollection<ElementId> filterableCategoryIds = ParameterFilterUtilities.GetAllFilterableCategories();
        var categoryFilter = new ElementMulticategoryFilter(filterableCategoryIds);

        var typeNameCache = new Dictionary<ElementId, string?>();

        IEnumerable<ElementSummary> summaries = doc.CollectElements()
            .WherePasses(categoryFilter)
            .WhereElementIsNotElementType()
            .Where(element => element is not ViewSheet)
            .Select(element => ToSummary(element, typeNameCache));

        List<CategoryTypeGroup> groups = GroupByCategoryAndType(summaries);
        int totalElements = groups.Sum(group => group.Count);

        string markdown = BuildMarkdown(
            modelFileName,
            DateTime.UtcNow,
            sheets,
            groups,
            totalElements);

        string temporaryPath = outputPath + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, markdown);
            FileCleaner.MoveOver(temporaryPath, outputPath);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning);
        }

        logger.LogInformation("Element data exported: {Path} ({Groups} groups, {Count} elements, {Sheets} sheets)",
            outputPath, groups.Count, totalElements, sheets.Count);
    }

    private static ElementSummary ToSummary(Element element, Dictionary<ElementId, string?> typeNameCache)
    {
        return new ElementSummary(
            element.Category?.Name ?? "Uncategorized",
            GetElementTypeName(element, typeNameCache) ?? "Unknown",
            GetParameterNames(element));
    }

    private static string? GetElementTypeName(Element element, Dictionary<ElementId, string?> typeNameCache)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId is null || typeId == ElementId.InvalidElementId)
        {
            return null;
        }

        if (!typeNameCache.TryGetValue(typeId, out string? typeName))
        {
            typeName = element.Document.GetElement(typeId)?.Name;
            typeNameCache[typeId] = typeName;
        }

        return typeName;
    }

    private static HashSet<string> GetParameterNames(Element element)
    {
        var names = new HashSet<string>();
        IList<Parameter> parameters = element.GetOrderedParameters();

        foreach (Parameter param in parameters)
        {
            if (param.Definition is not null)
            {
                _ = names.Add(param.Definition.Name);
            }
        }

        return names;
    }

    private static List<CategoryTypeGroup> GroupByCategoryAndType(IEnumerable<ElementSummary> summaries)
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

    private static string BuildMarkdown(
        string revitFileName,
        DateTime exportTimeUtc,
        IReadOnlyList<SheetModel> sheets,
        IReadOnlyList<CategoryTypeGroup> groups,
        int totalElements)
    {
        var sb = new StringBuilder();
        _ = sb.AppendLine("# Element Data Export");
        _ = sb.AppendLine();
        _ = sb.AppendLine($"- export_time: {exportTimeUtc:O}");
        _ = sb.AppendLine($"- revit_file: {revitFileName}");
        _ = sb.AppendLine($"- total_elements: {totalElements}");
        _ = sb.AppendLine($"- sheets: {sheets.Count}");
        _ = sb.AppendLine();
        _ = sb.AppendLine("## Sheets (Project Browser)");
        _ = sb.AppendLine();
        MarkdownTable.AppendHeader(sb, "#", "number", "name", "group");

        for (int i = 0; i < sheets.Count; i++)
        {
            SheetModel sheet = sheets[i];
            MarkdownTable.AppendRow(sb, i + 1, sheet.SheetNumber, sheet.SheetName, sheet.OrganizationGroupName);
        }

        _ = sb.AppendLine();
        MarkdownTable.AppendHeader(sb, "category", "type", "count", "parameters");

        foreach (CategoryTypeGroup group in groups)
        {
            string parameters = string.Join(", ", group.ParameterNames.OrderBy(p => p, StringComparer.Ordinal));
            MarkdownTable.AppendRow(sb, group.Category, group.Type, group.Count, parameters);
        }

        return sb.ToString();
    }

    private sealed record ElementSummary(string Category, string Type, IReadOnlyCollection<string> ParameterNames);

    private sealed class CategoryTypeGroup(string category, string type)
    {
        public string Category { get; } = category;
        public string Type { get; } = type;
        public int Count { get; set; }
        public HashSet<string> ParameterNames { get; init; } = [];
    }
}
