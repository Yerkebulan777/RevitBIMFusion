using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, ILogger<TaskExecutor> logger)
{
    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest request)
    {
        OpenOptions openOptions = CreateWorkerOpenOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        using var dialogMonitor = new RevitDialogMonitor(application, logger);

        UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

        if (uidoc is not null)
        {
            logger.LogInformation("Revit file opened: {Path}", task.FilePath);
            IReadOnlyList<string> linkWarnings = LinkHelper.ManageDocumentLinks(uidoc.Document, request.SectionName, logger);

            return ExecuteExport(uidoc, task.FilePath, request, linkWarnings);
        }

        logger.LogError("Failed to open document: {Path}", task.FilePath);
        return ResultFile.Failed(ErrorFormatter.WithFilePath(task.FilePath, "Не удалось открыть документ"));
    }


    private ResultFile ExecuteExport(
        UIDocument uidoc,
        string revitFilePath,
        ExportRequest request,
        IReadOnlyList<string> linkWarnings)
    {
        logger.LogInformation("Export base: {BaseDirectory} (source: {RevitPath})",
            PathNormalizer.SanitizeForLog(request.BaseDirectory),
            PathNormalizer.SanitizeForLog(revitFilePath));

        ExportResult result = exportCoordinator.Export(uidoc, request);

        if (result.IsSuccess)
        {
            logger.LogInformation("Export successful: {OutputPath}", result.OutputPath);
            return ResultFile.Done(result.OutputPath, FormatLinkWarning(revitFilePath, linkWarnings));
        }

        logger.LogError("Export failed: {Message}", result.Message);
        return ResultFile.Failed(ErrorFormatter.WithFilePath(revitFilePath, result.Message));
    }


    private static string? FormatLinkWarning(string revitFilePath, IReadOnlyList<string> linkWarnings) => linkWarnings.Count == 0 ? null : ErrorFormatter.WithFilePath(revitFilePath, string.Join("; ", linkWarnings));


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
