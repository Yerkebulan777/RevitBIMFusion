using Autodesk.Revit.UI;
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
    public const bool StopOnFirstError = false;

    public Result Execute(ExternalCommandData commandData, out string message)
    {
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Cancelled;
        string? resultFilePath = null;

        // ── 1. Resolve task file path ─────────────────────────────────────
        if (TaskFilePathResolver.TryResolve(out string? taskFilePath))
        {
            try
            {
                TaskFile? task = TaskFileParser.Parse(taskFilePath!);

                resultFilePath = task.ResultFilePath;

                logger.LogInformation("Running command {Command} on {File} (commandId={CommandId})", task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(commandData.Application, task, StopOnFirstError);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Execution failed for task {Path}", taskFilePath);

                Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null
                    ? ex.InnerException
                    : ex;

                string errorMessage = WorkerErrorFormatter.FormatUserError(rootCause);
                resultFile = ResultFile.Failed(errorMessage, ex.ToString());
            }
        }

        // ── 4. Атомное письмо ResultFile (старание, никогда не бросает) ───────
        if (resultFilePath is not null && ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger))
        {
            logger.LogInformation("Result written to {Path}: status={Status}", resultFilePath, resultFile.Status);
        }

        // ── 5. Terminate Revit (headless Worker run only) ─────────────────
        if (TaskFilePathResolver.IsHeadlessLaunch())
        {
            if (resultFilePath is not null)
            {
                (revitResult, message) = ResultMapper.ToRevitResult(resultFile);
            }

            RevitFileHelper.CloseRevitApplication(commandData.Application);
        }

        message = "Cancelled: no task file selected.";
        logger.LogInformation(message);
        return revitResult;
    }



}
