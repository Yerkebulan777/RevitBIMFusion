using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Autodesk.Revit.UI;
using CommonUtils.Logging;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Commands;

public abstract class ExportCommandHandler(ExportCoordinator exportCoordinator, ExportType exportType, ILogger logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (!ActiveDocumentHelper.TryGetSavedActiveDocument(commandData.Application, out UIDocument uidoc, out string failureReason))
        {
            logger.LogWarning("{ExportType} export skipped: {Reason}", exportType, failureReason);
            message = "Откройте и сохраните проект Revit перед экспортом.";
            return Result.Failed;
        }

        ExportRequest request;
        try
        {
            request = ExportRequest.FromDocument(uidoc.Document, exportType);
        }
        catch (InvalidOperationException ex) when (exportType == ExportType.Nwc)
        {
            logger.LogWarning(ex, "Cannot resolve NWC source");
            message = ex.Message;
            return Result.Failed;
        }

        LogManager.Initialize(request.RevitFileName, exportType.ToString());

        ExportResult result = exportCoordinator.Export(uidoc, request);

        ResultFile outcome = ResultFileMapper.FromExport(result, request.SourceRvtPath, []);
        (Result revitResult, message) = Present(outcome);
        LogManager.Shutdown();
        return revitResult;
    }

    private (Result Result, string Message) Present(ResultFile outcome)
    {
        string title = exportType == ExportType.Data ? "Экспорт данных" : $"Экспорт {exportType.ToString().ToUpperInvariant()}";

        if (outcome.Status == ResultStatus.Done)
        {
            logger.LogInformation("{ExportType} export done: {OutputPath}", exportType, outcome.OutputFiles);
            if (outcome.WarningMessage is not null)
            {
                _ = TaskDialog.Show(title, $"{outcome.OutputFiles}\n\n{outcome.WarningMessage}");
            }

            RevealInExplorer(outcome.OutputFiles);
            return (Result.Succeeded, string.Empty);
        }

        logger.LogWarning("{ExportType} export failed: {Message}", exportType, outcome.ErrorMessage);
        return (Result.Failed, $"{title}: не выполнен.\n\n{outcome.ErrorMessage}\n\nЖурнал: Документы\\RevitBIMFusion\\Logs");
    }

    /// <summary>Opens the output folder (DWG) or the folder of the output file with that file selected.</summary>
    private void RevealInExplorer(string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        ProcessStartInfo startInfo = Directory.Exists(outputPath)
            ? new ProcessStartInfo(outputPath) { UseShellExecute = true }
            : new ProcessStartInfo("explorer.exe", $"/select,\"{outputPath}\"");

        try
        {
            using Process? _ = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Open export output failed: {OutputPath}", outputPath);
        }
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
