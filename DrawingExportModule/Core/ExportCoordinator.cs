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
        if (request.ExportType == ExportType.Dwg)
        {
            try
            {
                string? journalPath = uidoc.Document.Application.RecordingJournalFilename;
                if (string.IsNullOrWhiteSpace(journalPath))
                {
                    _logger.LogWarning("Revit journal path unavailable");
                }
                else
                {
                    _logger.LogInformation("Revit journal: {JournalPath}", journalPath);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                _logger.LogWarning(ex, "Revit journal path unavailable");
            }
        }

        _logger.LogInformation("Start {ExportType} export for {FileName}", request.ExportType, request.RevitFileName);

        if (!_processors.TryGetValue(request.ExportType, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {request.ExportType} not found");
        }

        if (CannotExport(uidoc, request.ExportType, out string failureReason))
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


    private static bool CannotExport(UIDocument? uidoc, ExportType exportType, out string failureReason)
    {
        Document? doc = uidoc?.Document;

        if (doc is null || !doc.IsValidObject)
        {
            failureReason = "no active document";
            return true;
        }

        if (exportType is ExportType.Pdf or ExportType.Dwg)
        {
            var organization = BrowserOrganization.GetCurrentBrowserOrganizationForSheets(doc);

            if (!SheetModelHelper.GetBrowserVisibleSheets(doc, organization).Any())
            {
                failureReason = "document contains no sheets";
                return true;
            }
        }

        failureReason = string.Empty;
        return false;
    }


}
