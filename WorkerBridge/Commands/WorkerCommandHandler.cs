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
                // Неверный JSON, недостающее поле, неожиданный сбой в исполнителе.Execute - все
                // приземлиться здесь. Построить ResultFile.Ошибка с stack trace, так что рабочий
                // видит структурированную ошибку, а не тайм-аут.
                // Для TypeInitializationException (например, PerTypeValues`1 на плохом
                // System.Runtime.CompilerServices.Unsafe binding) the runtime-generated
                // Сообщение просто «Инициализатор типа для 'X' создал исключение.»
                // и фактическая причина (MissingMethodException / FileLoadException)
                // скрывается внутри InnerException. Явно выявляй это, чтобы рабочий бот
                // HTML-отчет (столбец Elements, errorDetails) показывает реальную коренную причину
                // при первой неисправности, а не после ручного прогула InnerException.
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

            RevitFileHelper.CloseRevitApplication(context.ExternalCommandData.Application, context.Document);
        }
    }
}
