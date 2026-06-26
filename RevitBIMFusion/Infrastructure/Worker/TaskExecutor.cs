using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using System.IO;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, ILogger<TaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Dictionary<string, ExportType> _commandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = ExportType.Pdf,
        ["DWG"] = ExportType.Dwg,
        ["NWC"] = ExportType.Nwc,
    };

    public ResultFile Execute(UIApplication application, TaskFile task)
    {
        var fileInfo = new FileInfo(task.FilePath);

        if (!fileInfo.Exists)
        {
            logger.LogWarning("File not found: {Path}", task.FilePath);
            return ResultFile.Failed($"File not found: {task.FilePath}");
        }

        if (!fileInfo.Extension.Equals(".rvt", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Invalid file extension: {Extension}", fileInfo.Extension);
            return ResultFile.Failed($"Invalid file extension: {fileInfo.Extension}");
        }

        if (!_commandMap.TryGetValue(task.CommandText, out ExportType exportType))
        {
            logger.LogError("Unsupported command: {Command}", task.CommandText);
            return ResultFile.Failed($"Unsupported command: {task.CommandText}.");
        }

        bool stopOnFirstError = !GetContinueOnError(task);

        OpenOptions openOptions = CreateWorkerOpenOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);

        // Headless run: no user to dismiss modal dialogs (audit warnings, missing third-party updater, etc.),
        // so they must be auto-resolved or the Worker hangs indefinitely.
        application.DialogBoxShowing += OnDialogShowing;
        logger.LogInformation("Revit dialog suppression enabled for {Path}", task.FilePath);

        try
        {
            UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

            if (uidoc is null)
            {
                logger.LogError("Failed to open document: {Path}", task.FilePath);
                return ResultFile.Failed($"Failed to open document: {task.FilePath}");
            }

            logger.LogInformation("Revit file opened: {Path}", task.FilePath);

            LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);

            return ExecuteExport(uidoc, exportType, stopOnFirstError, task.FilePath);
        }
        finally
        {
            application.DialogBoxShowing -= OnDialogShowing;
            logger.LogInformation("Revit dialog suppression disabled for {Path}", task.FilePath);
        }
    }

    private void OnDialogShowing(object? sender, DialogBoxShowingEventArgs e)
    {
        string output = RevitDialogHandler.HandleDialogShowingEvent(sender, e);

        if (!string.IsNullOrWhiteSpace(output))
        {
            logger.LogWarning("Revit dialog suppressed: {DialogOutput}", output);
        }
    }

    // continueOnError — единственный поддерживаемый ключ TaskFile.options (BimPluginContract.md).
    // По контракту дефолт false → экспорт останавливается на первой ошибке (StopOnFirstError = true).
    private static bool GetContinueOnError(TaskFile task) =>
        task.Options.TryGetValue("continueOnError", out string? raw)
        && bool.TryParse(raw, out bool value)
        && value;

    private ResultFile ExecuteExport(UIDocument uidoc, ExportType exportType, bool stopOnFirstError, string revitFilePath)
    {
        var request = ExportRequest.FromDocument(uidoc.Document, openFolderAfterExport: true, stopOnFirstError) with
        {
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
        };

        ExportResult result = exportCoordinator.Export(uidoc, exportType, request);

        if (result.IsSuccess)
        {
            logger.LogInformation("Export successful: {OutputPath}", result.OutputPath);
            return ResultFile.Done(result.OutputPath);
        }

        // Partial: часть листов экспортирована, deliverable неполный → wire-статус остаётся Failed
        // (контракт result-файла не имеет partial), но логируем как предупреждение, а не ошибку.
        if (result.IsPartial)
        {
            logger.LogWarning("Export completed with errors: {Message}", result.Message);
        }
        else
        {
            logger.LogError("Export failed: {Message}", result.Message);
        }

        return ResultFile.Failed(result.Message);
    }

    private static OpenOptions CreateWorkerOpenOptions()
    {
        var options = new OpenOptions
        {
            Audit = true,
            DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets,
        };

        options.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));

        return options;
    }
}
