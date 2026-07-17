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

        // Watchdog больше не создаётся на каждую задачу: он живёт всё время работы приложения
        // и создаётся в Application.OnStartup. Создание его здесь приводило к подписке на Idling
        // во время выполнения Idling (headless-режим) → InvalidOperationException.

        UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

        if (uidoc is not null)
        {
            logger.LogInformation("Revit file opened: {Path}", task.FilePath);
            LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);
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

        // Некоторые форматы (например NWC) выполняют один длинный синхронный вызов Revit API,
        // в течение которого Windows видит процесс как "не отвечает" — это не зависание.
        RevitProcessWatchdog.Current?.Suspend();

        try
        {
            ExportResult result = exportCoordinator.Export(uidoc, request);

            if (result.IsSuccess)
            {
                logger.LogInformation("Export successful: {OutputPath}", result.OutputPath);
                return ResultFile.Done(result.OutputPath);
            }

            logger.LogError("Export failed: {Message}", result.Message);
            return ResultFile.Failed(result.Message);
        }
        finally
        {
            RevitProcessWatchdog.Current?.Resume();
        }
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
