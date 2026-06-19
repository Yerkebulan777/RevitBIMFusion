using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>
/// Orchestrates the BIM Worker flow:
/// <list type="number">
///   <item>Resolve the task-file path through CLI args or a manual file picker.</item>
///   <item>Parse the task JSON and validate the result path.</item>
///   <item>Run the command through <see cref="IBimTaskExecutor"/>.</item>
///   <item>Map the resulting <see cref="ResultFile"/> to a Revit Result and UI message.</item>
///   <item>Atomically write the result file and clean up the task file in a finally block
///         so the worker always observes an outcome, never a timeout.</item>
/// </list>
/// <para>
/// Input/output translation lives in <see cref="TaskFilePathResolver"/> and
/// <see cref="ResultMapper"/>. Persistence and cleanup live in <see cref="ResultFileWriter"/>
/// and <see cref="PathHelper"/>. This handler owns only the orchestration order and the
/// single source of truth for "what ResultFile to write on every path through Execute".
/// </para>
/// </summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        string? taskFilePath = TaskFilePathResolver.Resolve();
        if (string.IsNullOrEmpty(taskFilePath))
        {
            // Only path that does NOT write a result file: the user cancelled the picker
            // (or headless host returned null). Production-CLI always has a task file
            // at args[4], so this branch is manual-debug only.
            message = "Cancelled: no task file selected.";
            logger.LogInformation("Cancelled: no task file selected.");
            return Result.Cancelled;
        }

        // Single source of truth for "what gets written": any return path below must
        // pass through finally with a populated resultFile/resultFilePath pair.
        string? resultFilePath = null;
        string? taskFilePathForCleanup = null;
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Failed;

        try
        {
            try
            {
                // taskFilePath is guaranteed non-null above.
                TaskFile task = TaskFileParser.Parse(taskFilePath!);
                resultFilePath = task.ResultFilePath;

                if (!string.IsNullOrEmpty(resultFilePath) && !PathHelper.IsValidFilePath(resultFilePath))
                {
                    logger.LogError("Invalid result file path from task: {Path}", resultFilePath);
                    throw new ArgumentException($"Invalid result file path: {resultFilePath}");
                }

                taskFilePathForCleanup = taskFilePath;
                logger.LogInformation(
                    "Running command {Command} on {File} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(context.ExternalCommandData.Application, task);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Bad JSON, missing field, unexpected crash in executor.Execute — all
                // land here. Build a ResultFile.Failed with the stack trace so the worker
                // sees a structured error, not a timeout.
                // For TypeInitializationException (e.g. PerTypeValues`1 on a bad
                // System.Runtime.CompilerServices.Unsafe binding) the runtime-generated
                // Message is just "The type initializer for 'X' threw an exception."
                // and the actual cause (MissingMethodException / FileLoadException)
                // hides inside InnerException. Surface it explicitly so the worker bot's
                // HTML report (Elements column, errorDetails) shows the real root cause
                // on the first failure, not after a manual InnerException drill-down.
                logger.LogError(ex, "Execution failed for task {Path}", taskFilePath);
                string errorMessage = $"AddIn failed: {ex.Message}";
                if (ex is TypeInitializationException && ex.InnerException is not null)
                {
                    errorMessage = $"AddIn failed: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";
                }
                resultFile = ResultFile.Failed(errorMessage, ex.ToString());
            }

            (revitResult, message) = ResultMapper.ToRevitResult(resultFile);
            return revitResult;
        }
        finally
        {
            // Guarantee write: result file is produced for every outcome except the
            // OpenFileDialog-cancellation case (revitResult == Cancelled and resultFilePath
            // is null). This is what stops the orchestrator from waiting on a timeout.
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
        }
    }
}
