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
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // Default: пишем failed-"no result produced" в resultFilePath, как только он станет известен.
        ResultFile resultFile = ResultFile.Failed("Worker command did not produce a result.");
        string? resultFilePath = null;
        Result revitResult = Result.Failed;

        try
        {
            // ── 1. Resolve task file path ─────────────────────────────────────
            string? taskFilePath = TaskFilePathResolver.Resolve();
            if (string.IsNullOrEmpty(taskFilePath))
            {
                // Headless production-режим без task.json: тихая отмена без result-файла
                // (контракт §Cases Where ResultFile Is Not Written, п.1). Не баг.
                message = "Cancelled: no task file selected.";
                logger.LogInformation("Cancelled: no task file selected.");
                return Result.Cancelled;
            }

            // ── 2. Parse TaskFile ──────────────────────────────────────────────
            // Parse ВНУТРИ try: parse-failure должна давать структурированный
            // ResultFile.Failed в try/finally → orchestrator видит, что произошло,
            // а не падает в exit-code fallback. Контракт §Cases, п.5.
            TaskFile task;
            try
            {
                task = TaskFileParser.Parse(taskFilePath!);
            }
            catch (Exception parseEx) when (parseEx is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(parseEx, "Failed to parse task file {Path}", taskFilePath);

                // Без resultFilePath мы не знаем, куда писать — задача пришла битой.
                // Возвращаем Result.Cancelled: orchestrator увидит exit code и
                // разберётся по своему retry-плану. Не делаем cwdFallback —
                // контракт запрещает add-in'у вычислять путь самому.
                message = $"Failed: invalid task file: {parseEx.Message}";
                return Result.Cancelled;
            }

            resultFilePath = task.ResultFilePath;

            // ── 3. Execute + map ───────────────────────────────────────────────
            try
            {
                logger.LogInformation(
                    "Running command {Command} on {File} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(context.ExternalCommandData.Application, task);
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

            (revitResult, message) = ResultMapper.ToRevitResult(resultFile);
            return revitResult;
        }
        finally
        {
            // ── 4. Atomic write ResultFile (best-effort, never throws) ───────
            // Очистку task.json делает orchestrator (контракт §TaskFile Location Rules);
            // add-in НИКОГДА не удаляет task-файл.
            if (resultFilePath is not null)
            {
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);
                if (primaryWritten)
                {
                    logger.LogInformation(
                        "Result written to {Path}: status={Status}",
                        CommonUtils.FileSystem.PathHelper.SanitizeForLog(resultFilePath),
                        resultFile.Status);
                }
            }

            // ── 5. Terminate Revit (headless Worker run) ──────────────────────
            // Это by design: orchestrator запустил revit.exe и ждёт exit-code.
            RevitFileHelper.CloseRevitApplication(context.ExternalCommandData.Application, context.Document);
        }
    }
}
