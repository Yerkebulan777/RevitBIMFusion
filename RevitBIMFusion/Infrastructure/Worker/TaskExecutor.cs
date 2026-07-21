using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DimensionModule.Core;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, PlanDimensionCoordinator dimensionCoordinator, ILogger<TaskExecutor> logger) : IBimTaskExecutor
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
            LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);

            if (string.Equals(task.CommandText, "DIMENSION", StringComparison.OrdinalIgnoreCase))
            {
                return ExecuteDimension(uidoc, task.FilePath);
            }

            return ExecuteExport(uidoc, task.FilePath, request);
        }

        logger.LogError("Failed to open document: {Path}", task.FilePath);
        return ResultFile.Failed($"Failed to open document: {task.FilePath}");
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


    private ResultFile ExecuteDimension(UIDocument uidoc, string revitFilePath)
    {
        ViewPlan? floorPlan = uidoc.Document.CollectElements()
            .OfClass<ViewPlan>()
            .Cast<ViewPlan>()
            .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan);

        if (floorPlan is null)
        {
            logger.LogError("No Floor Plan view found: {Path}", revitFilePath);
            return ResultFile.Failed("Document contains no Floor Plan view.");
        }

        uidoc.ActiveView = floorPlan;

        var request = new DimensionRequest { UiDocument = uidoc, TargetView = floorPlan };
        DimensionResult result = dimensionCoordinator.Execute(request);

        if (!result.IsSuccess)
        {
            logger.LogError("Auto-dimension failed: {Message}", result.Message);
            return ResultFile.Failed(result.Message);
        }

        uidoc.Document.Save();
        logger.LogInformation("Auto-dimension successful, saved: {Path}", revitFilePath);
        return ResultFile.Done(revitFilePath);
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
