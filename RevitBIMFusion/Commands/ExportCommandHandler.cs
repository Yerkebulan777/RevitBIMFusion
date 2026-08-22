using Autodesk.Revit.UI;
using CommonUtils.Logging;
using DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Failures;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

/// <summary>Экспорт активного документа в один формат напрямую, без Worker-контракта (TaskFile/ResultFile).</summary>
public abstract class ExportCommandHandler(
    ExportCoordinator exportCoordinator,
    ExportType exportType,
    ILogger logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is null)
        {
            message = $"{exportType} export skipped: no active document.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        string pathName = uidoc.Document.PathName;

        if (string.IsNullOrWhiteSpace(pathName))
        {
            message = $"{exportType} export skipped: document is not saved to disk.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        var request = ExportRequest.FromDocument(uidoc.Document, exportType);

        LogManager.Initialize(request.RevitFileName, exportType.ToString());

        IReadOnlyList<string> linkWarnings;
        ExportResult result;

        using (var dialogMonitor = new RevitDialogMonitor(commandData.Application, logger))
        {
            linkWarnings = LinkHelper.ManageDocumentLinks(uidoc.Document, request.SectionName, logger);
            result = exportCoordinator.Export(uidoc, request);
        }

        if (result.IsSuccess)
        {
            logger.LogInformation("{ExportType} export done: {OutputPath}", exportType, result.OutputPath);
            message = $"{exportType} export done: {result.OutputPath}";
            return Result.Succeeded;
        }

        logger.LogWarning("{ExportType} export failed: {Message}", exportType, result.Message);
        message = linkWarnings.Count == 0 ? result.Message : $"{result.Message}\nLinks: {string.Join("; ", linkWarnings)}";
        return Result.Failed;
    }
}

public sealed class ExportPdfHandler(ExportCoordinator coordinator, ILogger<ExportPdfHandler> logger)
    : ExportCommandHandler(coordinator, ExportType.Pdf, logger);

public sealed class ExportDwgHandler(ExportCoordinator coordinator, ILogger<ExportDwgHandler> logger)
    : ExportCommandHandler(coordinator, ExportType.Dwg, logger);

public sealed class ExportNwcHandler(ExportCoordinator coordinator, ILogger<ExportNwcHandler> logger)
    : ExportCommandHandler(coordinator, ExportType.Nwc, logger);

public sealed class ExportIfcHandler(ExportCoordinator coordinator, ILogger<ExportIfcHandler> logger)
    : ExportCommandHandler(coordinator, ExportType.Ifc, logger);

public sealed class ExportDataHandler(ExportCoordinator coordinator, ILogger<ExportDataHandler> logger)
    : ExportCommandHandler(coordinator, ExportType.Data, logger);
