using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;

public sealed class ExportCoordinator(IEnumerable<IExportProcessor> processors, ILogger<ExportCoordinator> logger)
{
    private readonly ILogger<ExportCoordinator> _logger = logger;
    private readonly Dictionary<ExportType, IExportProcessor> _processors = processors.ToDictionary(p => p.Type);

    public ExportResult Export(UIDocument uidoc, ExportRequest request)
    {
        _logger.LogInformation("Start {ExportType} export for {FileName}", request.ExportType, request.RevitFileName);

        if (!_processors.TryGetValue(request.ExportType, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {request.ExportType} not found");
        }

        if (!CanExport(uidoc, request.ExportType, out string failureReason))
        {
            _logger.LogWarning("{ExportType} export skipped: {Reason}", request.ExportType, failureReason);
            return ExportResult.Failure($"{request.ExportType} export skipped: {failureReason}");
        }

        try
        {
            return processor.Execute(uidoc, request);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Export {ExportType} failed", request.ExportType);
            return ExportResult.Failure($"{request.ExportType} export failed: {ex.Message}");
        }
    }

    private static bool CanExport(UIDocument? uidoc, ExportType exportType, out string failureReason)
    {
        Document? doc = uidoc?.Document;

        if (doc is null || !doc.IsValidObject)
        {
            failureReason = "no active document";
            return false;
        }

        using FilteredElementCollector collector = doc.CollectElements();
        if (collector.WhereElementIsNotElementType().GetElementCount() == 0)
        {
            failureReason = "document contains no elements";
            return false;
        }

        if (exportType is ExportType.Pdf or ExportType.Dwg && !SheetModelHelper.HasSheets(doc))
        {
            failureReason = "document contains no sheets";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }


}
