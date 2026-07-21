using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Logging;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Diagnostics;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>
/// Выполняет задачу BIM Worker и атомарно записывает результат.
/// </summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        if (TaskFilePathResolver.TryResolve(out string? taskFilePath, out bool isHeadless))
        {
            return Execute(commandData.Application, taskFilePath!, isHeadless, out message);
        }

        message = "Cancelled: no request file selected.";
        logger.LogInformation(message);
        return Result.Cancelled;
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

            LogManager.Initialize(task.FilePath, task.CommandText);

            logger.LogInformation("Running cmd {CommandText} ", task.CommandText);

            (ResultFile? freshResult, ExportRequest? request) = CheckFreshResult(task);

            resultFile = freshResult ?? executor.Execute(application, task, request!);

        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            resultFile = HandleExecutionError(ex, taskFilePath);
        }

        executionTimer.Stop();

        resultFile = resultFile with { ExecutionTimeMilliseconds = executionTimer.ElapsedMilliseconds };

        Result revitResult;

        (revitResult, message) = WriteResultAndGetOutcome(resultFile, resultFilePath, taskFilePath, isHeadless);

        if (isHeadless)
        {
            RevitFileHelper.CloseRevitApplication(application);
        }

        return revitResult;
    }


    private (ResultFile? Result, ExportRequest? Request) CheckFreshResult(TaskFile task)
    {
        if (Enum.TryParse(task.CommandText, ignoreCase: true, out ExportType exportType))
        {
            var request = ExportRequest.FromRevitPath(task.FilePath, exportType);

            if (request.IsFreshOutputAvailable(task.FilePath, out string outputPath))
            {
                logger.LogInformation("Output already up-to-date: {Path}", outputPath);
                return (ResultFile.Done(outputPath), request);
            }

            return (null, request);
        }

        if (string.Equals(task.CommandText, "DIMENSION", StringComparison.OrdinalIgnoreCase))
        {
            // Не экспорт: нет выходного файла для проверки свежести, всегда выполняется заново.
            return (null, null);
        }

        return (ResultFile.Failed("Unsupported command."), null);
    }


    private ResultFile HandleExecutionError(Exception ex, string taskFilePath)
    {
        logger.LogError(ex, "Execution failed for request {TaskPath}", taskFilePath);

        Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

        return ResultFile.Failed(ErrorFormatter.FormatUserError(rootCause), ex.ToString());
    }


    private (Result, string) WriteResultAndGetOutcome(ResultFile? resultFile, string? resultFilePath, string taskFilePath, bool isHeadless)
    {
        if (resultFilePath is null)
        {
            logger.LogWarning("Cancelled: request file could not be parsed.");
            return (Result.Cancelled, "Cancelled: request file could not be parsed.");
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
                // ResultFile уже записан, поэтому неудаление task-файла не критично — логируем как warning,
                // а не error (см. Docs/BimPluginContract.md → Atomic Write And Cleanup).
                FileCleaner.DeleteExistsFile(taskFilePath, logger, LogLevel.Warning);
            }
        }

        return (revitResult, message);
    }


    private static bool IsRecoverable(Exception ex) => ex is not OutOfMemoryException and not StackOverflowException;


}
