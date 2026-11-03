using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace WorkerBridge.Services;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, ILogger<TaskExecutor> logger)
{
    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest request, string temporaryRevitFilePath)
    {
        OpenOptions openOptions = RevitFileHelper.CreateAuditDetachOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        using var dialogMonitor = new RevitDialogMonitor(application, logger, TaskFilePathResolver.TryResolveEnvTaskFile(out _));

        UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

        if (uidoc is not null)
        {
            logger.LogInformation("Revit file opened: {Path}", task.FilePath);
            IReadOnlyList<string> linkWarnings = LinkHelper.ManageDocumentLinks(uidoc.Document, request.SectionName, logger);
            ModelPath temporaryModelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(temporaryRevitFilePath);
            RevitFileHelper.SaveAs(uidoc.Document, temporaryModelPath);
            logger.LogInformation("Detached Revit file saved: {Path}", PathNormalizer.SanitizeForLog(temporaryRevitFilePath));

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
        }
        else
        {
            logger.LogError("Export failed: {Message}", result.Message);
        }

        return ResultFileMapper.FromExport(result, revitFilePath, linkWarnings);
    }
}
