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
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        string? taskFilePath = TaskFilePathResolver.Resolve();
        Result revitResult = Result.Failed;

        if (string.IsNullOrEmpty(taskFilePath))
        {
            message = "Cancelled: no task file selected.";
            logger.LogInformation("Cancelled: no task file selected.");
            return Result.Cancelled;
        }

        TaskFile task = TaskFileParser.Parse(taskFilePath!);
        string resultFilePath = task.ResultFilePath;

        try
        {
            try
            {
                logger.LogInformation("Running command {Command} on {File} (commandId={CommandId})", task.CommandText, task.FilePath, task.CommandId);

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
            // Запишите файл результатов, если это возможно, но не переопределите отмененный результат Revit, чтобы обеспечить правильную очистку.
            if (revitResult != Result.Cancelled || resultFilePath is not null)
            {
                // Запишите файл результатов в безопасном режиме, чтобы избежать перезаписи существующего файла результатов.
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);

                if (primaryWritten && resultFilePath is not null)
                {
                    logger.LogInformation("Result written to {Path}: status={Status}", PathHelper.SanitizeForLog(resultFilePath), resultFile.Status);
                }
            }

            if (taskFilePath is not null)
            {
                PathHelper.CleanupFiles([taskFilePath]);
            }

            RevitFileHelper.CloseRevitApplication(context.ExternalCommandData.Application, context.Document);
        }
    }
}
