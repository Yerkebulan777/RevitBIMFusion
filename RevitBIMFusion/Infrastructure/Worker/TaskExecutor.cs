using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Diagnostics;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, ILogger<TaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Dictionary<string, ExportType> _commandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = ExportType.Pdf,
        ["DWG"] = ExportType.Dwg,
        ["NWC"] = ExportType.Nwc,
        ["IFC"] = ExportType.Ifc,
        ["DATA"] = ExportType.Data,
    };

    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest? request = null)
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

        OpenOptions openOptions = CreateWorkerOpenOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        using var dialogMonitor = new RevitDialogMonitor(application, logger);
        using var watchdog = new RevitProcessWatchdog(logger);

        UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

        if (uidoc is null)
        {
            logger.LogError("Failed to open document: {Path}", task.FilePath);
            return ResultFile.Failed($"Failed to open document: {task.FilePath}");
        }

        logger.LogInformation("Revit file opened: {Path}", task.FilePath);
        LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);

        try
        {
            return ExecuteExport(uidoc, exportType, true, task.FilePath, request);
        }
        finally
        {
            try
            {
                if (uidoc.Document.IsModified)
                {
                    logger.LogDebug("Skipping document close: active document may not be closed from API");
                }
            }
            catch
            {
                // Document.Close() is not allowed on the active document from an external command.
                // This is a Revit API constraint — the document will close when Revit unloads the add-in.
            }
        }
    }

    private ResultFile ExecuteExport(UIDocument uidoc, ExportType exportType, bool stopOnFirstError, string revitFilePath, ExportRequest? request = null)
    {
        request ??= ExportRequest.FromRevitPath(revitFilePath, exportType, stopOnFirstError);

        logger.LogInformation("Export base: {BaseDirectory} (source: {RevitPath})",
            PathNormalizer.SanitizeForLog(request.BaseDirectory),
            PathNormalizer.SanitizeForLog(revitFilePath));

        ExportResult result = exportCoordinator.Export(uidoc, request);

        if (result.IsSuccess)
        {
            logger.LogInformation("Export successful: {OutputPath}", result.OutputPath);
            return ResultFile.Done(result.OutputPath);
        }

        logger.LogError("Export failed: {Message}", result.Message);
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
