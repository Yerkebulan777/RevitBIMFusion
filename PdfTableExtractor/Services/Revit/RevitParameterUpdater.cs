using Autodesk.Revit.DB;

using Microsoft.Extensions.Logging;
using PdfTableExtractor.Abstractions;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Services.Revit;

/// <summary>
/// Writes mark/value pairs to Revit elements.
/// </summary>
public sealed class RevitParameterUpdater : IRevitParameterUpdater
{
    private readonly ILogger<RevitParameterUpdater> _logger;

    public RevitParameterUpdater(ILogger<RevitParameterUpdater> logger)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));
        _logger = logger;
    }

    public ApplyDataResult Apply(Document document, Definition targetParameter, IReadOnlyDictionary<string, string> markToValue)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(document, nameof(document));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(targetParameter, nameof(targetParameter));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(markToValue, nameof(markToValue));

        List<Element> candidates = CollectElements(document, targetParameter, out string? preflightError);

        return !string.IsNullOrEmpty(preflightError)
            ? new ApplyDataResult(false, 0, 0, preflightError!)
            : candidates.Count == 0
            ? new ApplyDataResult(false, 0, 0, "No elements contain both the Mark parameter and the selected target parameter.")
            : ApplyValues(document, targetParameter, markToValue, candidates);
    }

    private List<Element> CollectElements(Document document, Definition targetParameter, out string? diagnostic)
    {
        diagnostic = null;
        List<Element> elements = [];

        try
        {
            FilteredElementCollector collector = new FilteredElementCollector(document).WhereElementIsNotElementType();

            foreach (Element element in collector)
            {
                Parameter? mark = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                Parameter? target = element.get_Parameter(targetParameter);

                if (!HasWritableValue(mark) || !HasWritableValue(target) || target.IsReadOnly)
                {
                    continue;
                }

                elements.Add(element);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to collect Revit elements for parameter update.");
            diagnostic = $"Error collecting elements: {ex.Message}";
        }

        _logger.LogInformation("Collected {Count} elements for parameter update.", elements.Count);

        return elements;
    }

    private ApplyDataResult ApplyValues(Document document, Definition targetParameter, IReadOnlyDictionary<string, string> markToValue, IReadOnlyList<Element> elements)
    {
        int updated = 0;
        int processed = 0;
        List<string> warnings = [];
        bool reportProgress = elements.Count > 100;
        int progressInterval = Math.Max(elements.Count / 10, 1);

        try
        {
            using Transaction transaction = new(document, "Import values from Excel");
            _ = transaction.Start();

            foreach (Element element in elements)
            {
                processed++;

                if (reportProgress && processed % progressInterval == 0)
                {
                    int percent = processed * 100 / elements.Count;
                    _logger.LogInformation("Progress: processed {Processed}/{Total} elements ({Percent}%)", processed, elements.Count, percent);
                }

                Parameter? markParameter = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                string? markValue = markParameter?.AsString();

                if (string.IsNullOrWhiteSpace(markValue))
                {
                    continue;
                }

                if (!markToValue.TryGetValue(markValue!, out string? newValue))
                {
                    continue;
                }

                Parameter? target = element.get_Parameter(targetParameter);

                if (target is null || target.IsReadOnly)
                {
                    warnings.Add($"Element {element.Id} has a read-only target parameter.");
                    continue;
                }

                if (!target.Set(newValue))
                {
                    warnings.Add($"Element {element.Id} rejected value '{newValue}'.");
                    continue;
                }

                updated++;
                _logger.LogDebug("Updated element {ElementId} (Mark: {Mark}) with value '{Value}'", element.Id, markValue, newValue);
            }

            _ = transaction.Commit();
            _logger.LogInformation("Finished applying Excel data. Updated {Updated}/{Total} elements.", updated, processed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to push Excel data into Revit.");
            return new ApplyDataResult(false, updated, processed, $"Error: {ex.Message}");
        }

        bool success = updated > 0;
        string message = success
            ? $"Updated {updated} of {processed} elements."
            : "No elements were updated with the provided Excel data.";

        if (warnings.Count > 0)
        {
            string warningBlock = string.Join(Environment.NewLine, warnings.Take(10));
            message = $"{message}{Environment.NewLine}{warningBlock}";

            if (warnings.Count > 10)
            {
                message = $"{message}{Environment.NewLine}... and {warnings.Count - 10} more warnings.";
            }
        }

        return new ApplyDataResult(success, updated, processed, message);
    }

    private static bool HasWritableValue(Parameter? parameter)
    {
        return parameter is { HasValue: true } && parameter.StorageType == StorageType.String;
    }
}
