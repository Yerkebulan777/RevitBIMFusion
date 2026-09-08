using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Core;

public sealed class ExportCoordinator(IEnumerable<IExportProcessor> processors, ILogger<ExportCoordinator> logger)
{
    private readonly Dictionary<ExportType, IExportProcessor> _processors = processors.ToDictionary(p => p.Type);
    private readonly ILogger<ExportCoordinator> _logger = logger;


    public ExportResult Export(UIDocument uidoc, ExportRequest request)
    {
        _logger.LogInformation("Start {ExportType} export for {FileName}", request.ExportType, request.RevitFileName);

        if (!_processors.TryGetValue(request.ExportType, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {request.ExportType} not found");
        }

        if (CanExport(uidoc, out string failureReason))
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


    private static bool CanExport(UIDocument? uidoc, out string failureReason)
    {
        Document? doc = uidoc?.Document;

        if (doc is null || !doc.IsValidObject)
        {
            failureReason = "no active document";
            return false;
        }

        if (!SheetModelHelper.HasSheets(doc))
        {
            failureReason = "document contains no sheets";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }


}
