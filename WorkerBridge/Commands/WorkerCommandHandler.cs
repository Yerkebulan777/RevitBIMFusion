using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.IO;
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
        string? taskFilePathForCleanup = null;
        var resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Failed;

        try
        {
            try
            {
                // taskFilePath гарантированно не null после проверки выше
                TaskFile task = TaskFileParser.Parse(taskFilePath);
                resultFilePath = task.ResultFilePath;

                if (!string.IsNullOrEmpty(resultFilePath) && !IsValidFilePath(resultFilePath))
                {
                    logger.LogError("Invalid result file path from task: {Path}", resultFilePath);
                    throw new ArgumentException($"Invalid result file path: {resultFilePath}");
                }

                taskFilePathForCleanup = taskFilePath;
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
            // Гарантия записи: ResultFile пишется при ЛЮБОМ исходе, кроме
            // OpenFileDialog cancellation (revitResult=Cancelled, resultFilePath=null).
            // Это критично для headless-режима — вызывающая система не должна ждать таймаут.
            if (revitResult != Result.Cancelled || resultFilePath is not null)
            {
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);
                if (primaryWritten && resultFilePath is not null)
                {
                    logger.LogInformation(
                        "Result written to {Path}: status={Status}",
                        CommonUtils.FileSystem.PathHelper.SanitizeForLog(resultFilePath), resultFile.Status);
                }
            }

            // Очистка temp-файлов: удаляем task-файл после обработки.
            // Вызывающая система может чистить файлы, но при AddIn-crash файл может остаться.
            if (taskFilePathForCleanup is not null)
            {
                CommonUtils.FileSystem.PathHelper.CleanupFiles([taskFilePathForCleanup]);
            }
        }
    }

    /// <summary>
    /// Production: находит task-файл из CLI-аргументов Revit, с валидацией формата.
    /// Manual debug: OpenFileDialog при отсутствии подходящего аргумента.
    /// </summary>
    /// <remarks>
    /// Ожидаемый формат:
    /// <c>/path/to/Revit.exe /command "{CommandText}" "{FilePath}" "{TaskFilePath}"</c>
    /// 0: исполняемый файл Revit
    /// 1: /command
    /// 2: commandText (напр. PDF)
    /// 3: filePath (.rvt файл)
    /// 4: taskFilePath (.json файл)
    ///
    /// Валидация: проверяет аргумент /command на позиции 1 и наличие .json на позиции 4.
    /// Если формат не совпадает — fallback на сканирование всех args (обратная совместимость).
    /// </remarks>
    private static string? ResolveTaskFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();

        if (args.Length >= 5
            && args[1].Equals("/command", StringComparison.OrdinalIgnoreCase)
            && args[4].EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && IsValidFilePath(args[4])
            && File.Exists(args[4]))
        {
            return args[4];
        }

        // Fallback: сканирование всех args на первый существующий .json
        if (args.Length > 1)
        {
            for (int i = 1; i < args.Length; i++)
            {
                string part = args[i];
                if (part.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && IsValidFilePath(part)
                    && File.Exists(part))
                {
                    return part;
                }
            }
        }

        return PromptForTaskFile();
    }


    private static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            char[] invalidChars = Path.GetInvalidPathChars();
            if (path.IndexOfAny(invalidChars) >= 0)
            {
                return false;
            }

            string fileName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
            if (fileName.IndexOfAny(invalidFileNameChars) >= 0)
            {
                return false;
            }

            string baseName = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(baseName))
            {
                return false;
            }

            string fullPath = Path.GetFullPath(path);
            return !string.IsNullOrEmpty(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException
                                    or PathTooLongException
                                    or NotSupportedException
                                    or IOException)
        {
            return false;
        }
    }

    private static string? PromptForTaskFile()
    {
        // Headless guard: on servers / CI / Telegram-Bot worker, Environment.UserInteractive
        // is false and ShowDialog() would either hang waiting for an invisible window
        // manager or return false. Surface the failure as a clean null so the handler
        // returns Result.Cancelled (no result-file written) instead of timing out.
        if (!Environment.UserInteractive)
        {
            return null;
        }

        // OpenFileDialog (Microsoft.Win32) не реализует IDisposable
        // ни на .NET Framework, ни на .NET 8.0-windows. Просто new().
        OpenFileDialog dlg = new()
        {
            Title = "Select Worker Task File",
            Filter = "Task JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
