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
    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest request)
    {
        OpenOptions openOptions = CreateWorkerOpenOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        using var dialogMonitor = new RevitDialogMonitor(application, logger);
        var watchdog = new RevitProcessWatchdog(application, logger);

        try
        {
            UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

            if (uidoc is not null)
            {
                logger.LogInformation("Revit file opened: {Path}", task.FilePath);
                LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);

                try
                {
                    return ExecuteExport(uidoc, task.FilePath, request);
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

            logger.LogError("Failed to open document: {Path}", task.FilePath);
            return ResultFile.Failed($"Failed to open document: {task.FilePath}");
        }
        finally
        {
            watchdog.Dispose();
        }
    }


    private ResultFile ExecuteExport(UIDocument uidoc, string revitFilePath, ExportRequest request)
    {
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
