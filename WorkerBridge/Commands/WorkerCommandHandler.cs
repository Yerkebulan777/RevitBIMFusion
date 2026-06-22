using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Оркестрация BIM-Worker flow: resolve path → parse → execute → map → write atomically.</summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        string? taskFilePath = TaskFilePathResolver.Resolve();

        if (string.IsNullOrEmpty(taskFilePath))
        {
            // Только путь, который НЕ записывает файл результата: пользователь отменил выбор.
            // (или хост без головного алгоритма возвращает null). Production-CLI всегда имеет файл задачи
            // at args[4], так что эта ветка является только для ручной отладки.
            message = "Cancelled: no task file selected.";
            logger.LogInformation("Cancelled: no task file selected.");
            return Result.Cancelled;
        }

        // Единственный источник правды для «того, что пишется»: любой обратный путь ниже должен
        // проходит наконец с заполненной парой resultFile/resultFilePath.
        string? resultFilePath = null;
        string? taskFilePathForCleanup = null;
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Failed;

        try
        {
            try
            {
                // taskFilePath is guaranteed non-null above. Parse validates ResultFilePath shape.
                TaskFile task = TaskFileParser.Parse(taskFilePath!);
                resultFilePath = task.ResultFilePath;
                taskFilePathForCleanup = taskFilePath;
                logger.LogInformation(
                    "Running command {Command} on {File} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(context.ExternalCommandData.Application, task);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Execution failed for task {Path}", taskFilePath);

                Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

                string errorMessage = WorkerErrorFormatter.FormatUserError(rootCause);

                resultFile = ResultFile.Failed(errorMessage, ex.ToString());
            }

            (revitResult, message) = ResultMapper.ToRevitResult(resultFile);

            return revitResult;
        }
        finally
        {
            if (revitResult != Result.Cancelled || resultFilePath is not null)
            {
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);
                if (primaryWritten && resultFilePath is not null)
                {
                    logger.LogInformation(
                        "Result written to {Path}: status={Status}",
                        PathHelper.SanitizeForLog(resultFilePath), resultFile.Status);
                }
            }

            // Clean up the task file. The orchestrator can clean it up itself, but if
            // the AddIn crashed the file may still be on disk.
            if (taskFilePathForCleanup is not null)
            {
                PathHelper.CleanupFiles([taskFilePathForCleanup]);
            }

            RevitFileHelper.CloseRevitApplication(context.ExternalCommandData.Application, context.Document);
        }
    }
}
