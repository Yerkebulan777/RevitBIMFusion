using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Diagnostics;
using System.IO;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Выполняет задачу BIM Worker и атомарно записывает результат.</summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (!TaskFilePathResolver.TryResolve(out string? taskFilePath, out bool isHeadless))
        {
            message = "Cancelled: no task file selected.";
            logger.LogInformation(message);
            return Result.Cancelled;
        }

        return Execute(commandData.Application, taskFilePath!, isHeadless, out message);
    }

    public Result Execute(UIApplication application, string taskFilePath, bool isHeadless, out string message)
    {
        var executionTimer = Stopwatch.StartNew();
        string? resultFilePath = null;
        ResultFile? resultFile;

        try
        {
            TaskFile task = TaskFileParser.Parse(taskFilePath);
            resultFilePath = task.ResultFilePath;

            InitializeTaskLogging(task);

            logger.LogInformation("Running cmd {CommandText} on {FilePath} (commandId={CommandId})",
                task.CommandText, task.FilePath, task.CommandId);

            resultFile = ExecuteOrSkipIfFresh(application, task);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            resultFile = HandleExecutionError(ex, taskFilePath);
        }

        executionTimer.Stop();
        resultFile = AttachExecutionTime(resultFile, executionTimer.ElapsedMilliseconds);

        Result revitResult;
        (revitResult, message) = WriteResultAndGetOutcome(resultFile, resultFilePath, taskFilePath, isHeadless);

        if (isHeadless)
        {
            RevitFileHelper.CloseRevitApplication(application);
        }

        return revitResult;
    }

    private void InitializeTaskLogging(TaskFile task)
    {
        LogManager.InitializeForTask(task.FilePath, task.CommandText, task.CommandId);
        LogManager.CleanupOldLogs(logger: logger);
    }

    private ResultFile ExecuteOrSkipIfFresh(UIApplication application, TaskFile task)
    {
        ResultFile? resultFile = CheckFreshResult(task, logger);

        if (resultFile is null)
        {
            return executor.Execute(application, task);
        }

        logger.LogInformation("Skipped: output is already up-to-date at {Output}", resultFile.OutputFiles ?? "?");
        return resultFile;
    }

    private ResultFile HandleExecutionError(Exception ex, string taskFilePath)
    {
        logger.LogError(ex, "Execution failed for task {TaskPath}", taskFilePath);

        Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

        return ResultFile.Failed(ErrorFormatter.FormatUserError(rootCause), ex.ToString());
    }

    private static ResultFile AttachExecutionTime(ResultFile resultFile, long elapsedMilliseconds)
    {
        return resultFile.Status == ResultStatus.Done
            ? resultFile with { ExecutionTimeMilliseconds = elapsedMilliseconds }
            : resultFile;
    }

    private (Result, string) WriteResultAndGetOutcome(ResultFile? resultFile, string? resultFilePath,
        string taskFilePath, bool isHeadless)
    {
        if (resultFilePath is null)
        {
            logger.LogWarning("Cancelled: task file could not be parsed.");
            return (Result.Cancelled, "Cancelled: task file could not be parsed.");
        }

        if (resultFile is null)
        {
            logger.LogWarning("Cancelled: result file is null.");
            return (Result.Cancelled, "Cancelled: result file is null.");
        }

        (Result revitResult, string message) = resultFile.Status switch
        {
            ResultStatus.Done => (Result.Succeeded, $"Done: {resultFile.OutputFiles} outputs."),
            ResultStatus.Cancelled => (Result.Cancelled, $"Cancelled: {resultFile.ErrorMessage}"),
            _ => (Result.Failed, $"Failed: {resultFile.ErrorMessage}"),
        };

        if (ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger))
        {
            logger.LogInformation("Result written to {Path}: status={Status}", resultFilePath, resultFile.Status);

            if (isHeadless)
            {
                TryDeleteTaskFile(taskFilePath, logger);
            }
        }

        return (revitResult, message);
    }

    /// <summary>Проверяет, актуален ли результат экспорта.
    /// Возвращает ResultFile.Done с путём к существующему файлу, если:
    /// - выходной файл (PDF/NWC) или все .dwg (DWG) существует,
    /// - его LastWriteTimeUtc &gt;= LastWriteTimeUtc исходного .rvt,
    /// - его LastWriteTimeUtc не старше 9 дней.
    /// Возвращает null, если нужно выполнять экспорт заново.
    /// Вычисляет пути по той же логике, что ExportRequest.FromRevitPath + процессоры.</summary>
    private static ResultFile? CheckFreshResult(TaskFile task, ILogger logger)
    {
        try
        {
            string revitFileName = Path.GetFileNameWithoutExtension(task.FilePath);
            string baseDir = DirectoryLocator.GetBaseDirectory(task.FilePath, out string _);

            if (TryGetExportDirectory(task, baseDir, revitFileName, out string? exportDir))
            {
                var sourceFile = new FileInfo(task.FilePath);
                if (!sourceFile.Exists)
                {
                    return null;
                }

                DateTime sourceModified = sourceFile.LastWriteTimeUtc;
                DateTime cutoff = DateTime.UtcNow.AddDays(-9);

                return task.CommandText == "DWG"
                    ? CheckDwgFreshness(exportDir!, sourceModified, cutoff, logger)
                    : CheckSingleFileFreshness(task.CommandText, exportDir!, revitFileName, sourceModified, cutoff, logger);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Freshness check failed, falling through to normal export");
            return null;
        }
    }

    private static bool TryGetExportDirectory(TaskFile task, string baseDir, string revitFileName, out string? exportDir)
    {
        exportDir = null;

        if (task.CommandText is not ("PDF" or "DWG" or "NWC") || !DirectoryLocator.TryGetExportFolderName(task.CommandText, out string folderName))
        {
            return false;
        }

        exportDir = task.CommandText == "DWG"
            ? Path.Combine(baseDir, folderName, revitFileName)
            : Path.Combine(baseDir, folderName);

        return true;
    }

    private static ResultFile? CheckDwgFreshness(string exportDir, DateTime sourceModified, DateTime cutoff, ILogger logger)
    {
        var exportDirInfo = new DirectoryInfo(exportDir);
        if (!exportDirInfo.Exists)
        {
            return null;
        }

        FileInfo[] dwgFiles = exportDirInfo.GetFiles("*.dwg");
        if (dwgFiles.Length == 0)
        {
            return null;
        }

        foreach (FileInfo dwg in dwgFiles)
        {
            if (dwg.LastWriteTimeUtc < sourceModified || dwg.LastWriteTimeUtc < cutoff)
            {
                return null;
            }
        }

        logger.LogInformation("Output is already up-to-date: {Count} DWG files in {Dir}",
            dwgFiles.Length, PathNormalizer.SanitizeForLog(exportDir));
        return ResultFile.Done(exportDir);
    }

    private static ResultFile? CheckSingleFileFreshness(string commandText, string exportDir, string revitFileName,
        DateTime sourceModified, DateTime cutoff, ILogger logger)
    {
        string extension = commandText == "PDF" ? ".pdf" : ".nwc";
        string outputPath = Path.Combine(exportDir, $"{revitFileName}{extension}");

        var outputFile = new FileInfo(outputPath);
        if (!outputFile.Exists)
        {
            return null;
        }

        if (outputFile.LastWriteTimeUtc < sourceModified)
        {
            logger.LogInformation("Output is stale: {Path} modified {Modified}, source modified {SourceModified}",
                PathNormalizer.SanitizeForLog(outputPath),
                outputFile.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                sourceModified.ToString("yyyy-MM-dd HH:mm:ss"));
            return null;
        }

        if (outputFile.LastWriteTimeUtc < cutoff)
        {
            logger.LogInformation("Output is too old: {Path} from {Modified}",
                PathNormalizer.SanitizeForLog(outputPath),
                outputFile.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss"));
            return null;
        }

        logger.LogInformation("Output is already up-to-date: {Path}",
            PathNormalizer.SanitizeForLog(outputPath));
        return ResultFile.Done(outputPath);
    }

    /// <summary>Пытается удалить входной TaskFile. Сбой не прерывает выполнение (лог как warning).</summary>
    private static void TryDeleteTaskFile(string? taskFilePath, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(taskFilePath))
        {
            return;
        }

        try
        {
            File.Delete(taskFilePath);
            logger.LogInformation("Task file deleted: {Path}", taskFilePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Failed to delete task file: {Path}", taskFilePath);
        }
    }
}
