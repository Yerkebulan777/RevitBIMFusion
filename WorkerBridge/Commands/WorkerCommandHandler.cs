using System.IO;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WorkerBridge.Core;

namespace WorkerBridge.Commands;

public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument uidoc = context.UiDocument;

        string? taskFilePath = ResolveTaskFilePath();

        // Единственный сценарий, когда ResultFile НЕ пишется: пользователь нажал Cancel
        // в OpenFileDialog при ручной отладке. В production-CLI Worker всегда кладёт task-файл,
        // и ResolveTaskFilePath находит его в Environment.GetCommandLineArgs.
        if (string.IsNullOrEmpty(taskFilePath))
        {
            message = "Cancelled: no task file selected.";
            logger.LogInformation("Cancelled: no task file selected.");
            return Result.Cancelled;
        }

        // Стейт-машина с одним местом записи. Любой return проходит через finally.
        string? resultFilePath = null;
        ResultFile resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Failed;

        try
        {
            try
            {
                TaskFile task = TaskFileParser.Parse(taskFilePath!);
                resultFilePath = task.ResultFilePath;
                logger.LogInformation(
                    "Running command {Command} on {File} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                resultFile = executor.Execute(uidoc, task);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Битый JSON, отсутствующее поле, неожиданный crash в executor.Execute —
                // ВСЁ попадает сюда. Сформировать ResultFile.Failed со stack trace и записать
                // в finally, чтобы Worker увидел ошибку, а не таймаут.
                logger.LogError(ex, "Execution failed for task {Path}", taskFilePath);
                resultFile = ResultFile.Failed(
                    $"AddIn failed: {ex.Message}",
                    ex.ToString());
            }

            // Маппинг ResultFile → Revit Result + UI-message.
            // Это чистая трансформация; никаких исключений здесь быть не должно.
            revitResult = resultFile.Status == ResultStatus.Done ? Result.Succeeded : Result.Failed;
            message = resultFile.Status == ResultStatus.Done
                ? $"Done: {resultFile.OutputFiles.Count} outputs."
                : $"Failed: {resultFile.ErrorMessage}";
            return revitResult;
        }
        finally
        {
            // Гарантия записи: даже если что-то экзотическое упало после try (например,
            // OOM при сериализации, недоступный диск), WriteSafe попытается fallback на
            // .error.json рядом. Это критично для headless-режима (Telegram Bot).
            if (revitResult != Result.Cancelled)
            {
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);
                if (primaryWritten)
                {
                    logger.LogInformation(
                        "Result written to {Path}: status={Status}",
                        resultFilePath, resultFile.Status);
                }
            }
        }
    }

    /// <summary>
    /// Production: первый CLI-аргумент Revit, указывающий на существующий .json.
    /// Manual debug: OpenFileDialog при отсутствии подходящего аргумента.
    /// </summary>
    private static string? ResolveTaskFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            for (int i = 1; i < args.Length; i++)
            {
                string part = args[i];
                if (part.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(part))
                    return part;
            }
        }
        return PromptForTaskFile();
    }

    private static string? PromptForTaskFile()
    {
        // OpenFileDialog реализует IDisposable на .NET Framework, но НЕ на .NET 8.0-windows.
        // conditional using — единственный кросс-платформенный способ.
#if NET5_0_OR_GREATER
        OpenFileDialog dlg = new()
#else
        using OpenFileDialog dlg = new()
#endif
        {
            Title = "Select Worker Task File",
            Filter = "Task JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
