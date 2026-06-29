using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>
/// Оркестрация BIM-Worker flow: resolve path → parse → execute → map → write atomically.
/// Всегда пишет ResultFile для каждого случая, который дошёл до try/finally —
/// parse-failure, executor-исключение, успех, ожидаемая отмена.
/// </summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Cancelled;
        string? resultFilePath = null;

        // ── 1. Resolve + parse + execute ─────────────────────────────
        if (TaskFilePathResolver.TryResolve(out string? taskFilePath))
        {
            try
            {
                TaskFile task = TaskFileParser.Parse(taskFilePath!);

                resultFilePath = task.ResultFilePath;

                logger.LogInformation("Running cmd {CommandText} on {FilePath} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(commandData.Application, task);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Execution failed for task {TaskPath}", taskFilePath);

                Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

                resultFile = ResultFile.Failed(ErrorFormatter.FormatUserError(rootCause), ex.ToString());
            }

            // ── 2. Map result + write ResultFile atomically ──────────
            // resultFilePath задан только при успешном парсинге TaskFile. Сбой парсинга
            // → Result.Cancelled без записи ResultFile (контракт BimPluginContract.md).
            if (resultFilePath is not null)
            {
                (revitResult, message) = resultFile.Status switch
                {
                    ResultStatus.Done => (Result.Succeeded, $"Done: {resultFile.OutputFiles} outputs."),
                    ResultStatus.Cancelled => (Result.Cancelled, $"Cancelled: {resultFile.ErrorMessage}"),
                    _ => (Result.Failed, $"Failed: {resultFile.ErrorMessage}"),
                };

                if (ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger))
                {
                    logger.LogInformation("Result written to {Path}: status={Status}", resultFilePath, resultFile.Status);
                }
            }
            else
            {
                message = "Cancelled: task file could not be parsed.";
                logger.LogWarning(message);
            }
        }
        else
        {
            message = "Cancelled: no task file selected.";
            logger.LogInformation(message);
        }

        // ── 3. Terminate Revit (headless Worker run only) ────────────
        // Статус последней команды — для финального баннера лога при останове Revit.
        SessionStatus.Last = resultFile.Status.ToString();

        if (TaskFilePathResolver.IsHeadlessLaunch())
        {
            RevitFileHelper.CloseRevitApplication(commandData.Application);
        }

        return revitResult;
    }
}
