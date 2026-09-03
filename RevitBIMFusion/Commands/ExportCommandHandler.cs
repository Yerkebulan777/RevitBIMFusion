using Autodesk.Revit.UI;
using CommonUtils.Logging;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Commands;

/// <summary>Экспорт активного документа в один формат. XML не пишется; пользователю — те же поля ResultFile, что у Worker.</summary>
public abstract class ExportCommandHandler(
    ExportCoordinator exportCoordinator,
    ExportType exportType,
    ILogger logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (!ActiveDocumentHelper.TryGetSavedActiveDocument(commandData.Application, out UIDocument uidoc, out string failureReason))
        {
            message = $"{exportType} export skipped: {failureReason}.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        var request = ExportRequest.FromDocument(uidoc.Document, exportType);

        LogManager.Initialize(request.RevitFileName, exportType.ToString());

        IReadOnlyList<string> linkWarnings;
        ExportResult result;

        // WHY: монитор должен сняться до диалога с итогом — иначе автоклик через 5 с.
        using (var dialogMonitor = new RevitDialogMonitor(commandData.Application, logger))
        {
            linkWarnings = LinkHelper.ManageDocumentLinks(uidoc.Document, request.SectionName, logger);
            result = exportCoordinator.Export(uidoc, request);
        }

        ResultFile outcome = ResultFileMapper.FromExport(
            result,
            FilePathHelper.TryGetWorksharingCentralPath(uidoc.Document),
            linkWarnings);
        (Result revitResult, message) = Present(outcome);
        return revitResult;
    }

    private (Result Result, string Message) Present(ResultFile outcome)
    {
        if (outcome.Status == ResultStatus.Done)
        {
            logger.LogInformation("{ExportType} export done: {OutputPath}", exportType, outcome.OutputFiles);
            string dialogBody = outcome.WarningMessage is null
                ? outcome.OutputFiles ?? string.Empty
                : $"{outcome.OutputFiles}\n\n{outcome.WarningMessage}";
            _ = TaskDialog.Show($"Экспорт {exportType.ToString().ToUpperInvariant()}", dialogBody);
            return (Result.Succeeded, string.Empty);
        }

        logger.LogWarning("{ExportType} export failed: {Message}", exportType, outcome.ErrorMessage);
        return (Result.Failed, outcome.ErrorMessage ?? string.Empty);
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
