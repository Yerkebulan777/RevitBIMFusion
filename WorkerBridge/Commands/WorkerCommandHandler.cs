using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;
using WorkerBridge.Core;

namespace WorkerBridge.Commands;

/// <summary>
/// Выполняет задачу BIM Worker и атомарно записывает результат.
/// </summary>
public sealed class WorkerCommandHandler(IReadOnlyList<IWorkerCommand> commands, ILogger<WorkerCommandHandler> logger)
{
    public Result Execute(UIApplication application, string taskFilePath, out string message)
    {
        var executionTimer = Stopwatch.StartNew();
        string? resultFilePath = null;
        string? revitFilePath = null;
        ResultFile? resultFile;
        PreparedWorkerCommand? prepared = null;

        try
        {
            TaskFile task = TaskFileParser.Parse(taskFilePath);

            resultFilePath = task.ResultFilePath;
            revitFilePath = task.FilePath;

            IWorkerCommand? command = ResolveCommand(task.CommandText);

            prepared = command?.Prepare(application, task);

            // Имя папки логов берётся у найденной команды: неизвестный commandText приходит из XML
            // без валидации и как сегмент пути увёл бы очистку логов за пределы Logs.
            LogManager.Initialize(
                prepared?.ModelName ?? Path.GetFileNameWithoutExtension(task.FilePath),
                command?.CommandText ?? "UNSUPPORTED");

            logger.LogInformation("Running cmd {CommandText} ", task.CommandText);

            resultFile = prepared is null ? ResultFile.Failed("Unsupported command.") : prepared.Run();

        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            resultFile = HandleExecutionError(ex, taskFilePath, revitFilePath);
        }

        executionTimer.Stop();

        resultFile = resultFile with
        {
            ExecutionTimeMilliseconds = executionTimer.ElapsedMilliseconds,
            TemporaryDirectoryPath = prepared?.TemporaryDirectoryPath,
        };

        Result revitResult;

        (revitResult, message) = WriteResultAndGetOutcome(resultFile, resultFilePath, taskFilePath);

        LogManager.ShutdownAndDiscardIfClean();

        RevitFileHelper.CloseRevitApplication(application);

        return revitResult;
    }


    private IWorkerCommand? ResolveCommand(string commandText)
    {
        foreach (IWorkerCommand command in commands)
        {
            if (string.Equals(command.CommandText, commandText, StringComparison.OrdinalIgnoreCase))
            {
                return command;
            }
        }

        logger.LogError("Unsupported command: {CommandText}", commandText);
        return null;
    }


    private ResultFile HandleExecutionError(Exception ex, string taskFilePath, string? revitFilePath)
    {
        logger.LogError(ex, "Execution failed for request {TaskPath}", taskFilePath);

        Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

        return ResultFile.Failed(ErrorFormatter.FormatUserError(rootCause, revitFilePath), ex.ToString());
    }


    private (Result, string) WriteResultAndGetOutcome(ResultFile? resultFile, string? resultFilePath, string taskFilePath)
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
            FileCleaner.DeleteExistsFile(taskFilePath, logger, LogLevel.Warning);
        }

        return (revitResult, message);
    }


    private static bool IsRecoverable(Exception ex) => ex is not OutOfMemoryException and not StackOverflowException;


}
