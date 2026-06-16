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
        string? taskFilePathForCleanup = null;
        ResultFile resultFile = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Failed;

        try
        {
            try
            {
                TaskFile task = TaskFileParser.Parse(taskFilePath!);
                resultFilePath = task.ResultFilePath;

                // Валидация resultFilePath перед использованием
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
            // Это критично для headless-режима (Telegram Bot) — Worker не должен ждать таймаут.
            if (revitResult != Result.Cancelled || resultFilePath is not null)
            {
                bool primaryWritten = ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger);
                if (primaryWritten)
                {
                    logger.LogInformation(
                        "Result written to {Path}: status={Status}",
                        CommonUtils.FileSystem.PathHelper.SanitizeForLog(resultFilePath), resultFile.Status);
                }
            }

            // Очистка temp-файлов: удаляем task-файл после обработки.
            // Worker тоже чистит (CleanupTempFiles), но при AddIn-crash файл может остаться.
            CommonUtils.FileSystem.PathHelper.CleanupFiles([taskFilePathForCleanup]);
        }
    }

    /// <summary>
    /// Production: находит task-файл из CLI-аргументов Revit, с валидацией формата.
    /// Manual debug: OpenFileDialog при отсутствии подходящего аргумента.
    /// </summary>
    /// <remarks>
    /// Ожидаемый формат (M5.3):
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

        // Быстрая валидация ожидаемого формата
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
                    return part;
            }
        }

        return PromptForTaskFile();
    }

    /// <summary>
    /// Проверяет, что путь не ссылается на системное устройство Windows и не содержит недопустимых символов.
    /// </summary>
    /// <remarks>
    /// Защита от попыток открытия: CON, PRN, AUX, NUL, COM1-9, LPT1-9, и путей с недопустимыми символами.
    /// </remarks>
    private static bool IsValidFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            // Проверка на недопустимые символы в пути
            char[] invalidChars = Path.GetInvalidPathChars();
            if (path.IndexOfAny(invalidChars) >= 0)
                return false;

            // Извлечение имени файла без расширения для проверки на зарезервированные имена
            string fileName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(fileName))
                return false;

            // Проверка имени файла на недопустимые символы
            char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
            if (fileName.IndexOfAny(invalidFileNameChars) >= 0)
                return false;

            // Удаление расширения для проверки базового имени
            string baseName = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(baseName))
                return false;

            // Зарезервированные имена устройств Windows (регистронезависимо)
            string[] reservedNames =
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };

            foreach (string reserved in reservedNames)
            {
                if (baseName.Equals(reserved, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            // Проверка на валидность пути через Path API
            string fullPath = Path.GetFullPath(path);
            return !string.IsNullOrEmpty(fullPath);
        }
        catch
        {
            // Любое исключение при валидации = невалидный путь
            return false;
        }
    }

    private static string? PromptForTaskFile()
    {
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
