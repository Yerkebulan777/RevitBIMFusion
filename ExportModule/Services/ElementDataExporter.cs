using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace ExportModule.Services;

/// <summary>Экспортирует агрегированный снимок модели Revit в Markdown для анализа.</summary>
public sealed class ElementDataExporter(ILogger<ElementDataExporter> logger)
{
    public void Export(Document doc, string outputPath)
    {
        string? directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        ICollection<ElementId> filterableCategoryIds = ParameterFilterElement.GetAllFilterableCategories();
        var categoryFilter = new ElementMulticategoryFilter(filterableCategoryIds);

        IEnumerable<ElementDataAggregator.ElementSummary> summaries = doc.CollectElements()
            .WherePasses(categoryFilter)
            .WhereElementIsNotElementType()
            .Select(ToSummary);

        List<ElementDataAggregator.CategoryTypeGroup> groups =
            ElementDataAggregator.GroupByCategoryAndType(summaries);
        int totalElements = groups.Sum(group => group.Count);

        string markdown = ElementDataAggregator.BuildMarkdown(
            Path.GetFileName(doc.PathName),
            DateTime.UtcNow,
            groups,
            totalElements);

        File.WriteAllText(outputPath, markdown);

        logger.LogInformation("Element data exported: {Path} ({Groups} groups, {Count} elements)",
            outputPath, groups.Count, totalElements);
    }

    private static ElementDataAggregator.ElementSummary ToSummary(Element element)
    {
        return new ElementDataAggregator.ElementSummary(
            element.Category?.Name ?? "Uncategorized",
            GetElementTypeName(element) ?? "Unknown",
            GetParameterNames(element));
    }

    private static string? GetElementTypeName(Element element)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId is not null && typeId != ElementId.InvalidElementId)
        {
            Element? type = element.Document.GetElement(typeId);
            return type?.Name;
        }

        return null;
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
}
