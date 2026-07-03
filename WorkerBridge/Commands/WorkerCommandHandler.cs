using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.IO;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Выполняет задачу BIM Worker и атомарно записывает результат.</summary>
public sealed class WorkerCommandHandler(IBimTaskExecutor executor, ILogger<WorkerCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        _ = ResultFile.Failed("Worker command did not produce a result.");
        Result revitResult = Result.Cancelled;
        string? resultFilePath = null;

        // ── 1. Поиск, разбор и выполнение ────────────────────────────
        if (TaskFilePathResolver.TryResolve(out string? taskFilePath))
        {
            ResultFile? resultFile;
            try
            {
                TaskFile task = TaskFileParser.Parse(taskFilePath!);

                resultFilePath = task.ResultFilePath;

                // Per-task лог: переключаем весь вывод на <RevitFileName>_<CommandText>.log
                LogManager.InitializeForTask(task.FilePath, task.CommandText, task.CommandId);
                LogManager.CleanupOldLogs(logger: logger);

                logger.LogInformation("Running cmd {CommandText} on {FilePath} (commandId={CommandId})",
                    task.CommandText, task.FilePath, task.CommandId);

                // Проверка: не выполнять уже завершённое задание.
                // Если выходной файл свежее исходного .rvt и не старше 9 дней — пропускаем.
                resultFile = CheckFreshResult(task, logger);

                if (resultFile is null)
                {
                    // Не свежо — выполняем полноценный экспорт (открытие Revit, печать, merge).
                    resultFile = executor.Execute(commandData.Application, task);
                }
                else
                {
                    logger.LogInformation("Skipped: output is already up-to-date at {Output}",
                        resultFile.OutputFiles ?? "?");
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Execution failed for task {TaskPath}", taskFilePath);

                Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null ? ex.InnerException : ex;

                resultFile = ResultFile.Failed(ErrorFormatter.FormatUserError(rootCause), ex.ToString());
            }

            // ── 2. Преобразование и запись результата ────────────────
            // Без разобранного TaskFile путь к ResultFile неизвестен.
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

                    // TaskFile больше не нужен: ResultFile уже на диске.
                    // Удаляем только в headless-режиме — в debug/OpenFileDialog
                    // файл может понадобиться для анализа.
                    if (TaskFilePathResolver.IsHeadlessLaunch())
                    {
                        TryDeleteTaskFile(taskFilePath, logger);
                    }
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

        if (TaskFilePathResolver.IsHeadlessLaunch())
        {
            RevitFileHelper.CloseRevitApplication(commandData.Application);
        }

        return revitResult;
    }

    /// <summary>Проверяет, актуален ли результат экспорта.
    /// Возвращает ResultFile.Done с путём к существующему файлу, если:
    /// - выходной файл (PDF/NWC) или все .dwg (DWG) существует,
    /// - его LastWriteTimeUtc &gt;= LastWriteTimeUtc исходного .rvt,
    /// - его LastWriteTimeUtc не старше 9 дней.
    /// Возвращает null, если нужно выполнять экспорт заново.
    /// Вычисляет пути по той же логике, что ExportRequest.FromRevitPath + процессоры.</summary>
    private static ResultFile? CheckFreshResult(TaskFile task, ILogger logger)
    {
        try
        {
            string revitFileName = Path.GetFileNameWithoutExtension(task.FilePath);

            // Директория экспорта и имя файла — та же логика, что в ExportRequest.FromRevitPath
            string baseDir = DirectoryLocator.GetBaseDirectory(task.FilePath, out string _);

            string folderName = task.CommandText switch
            {
                "PDF" => "03_PDF",
                "DWG" => "02_DWG",
                "NWC" => "05_NWC",
                _ => null,
            };

            if (folderName is null)
            {
                return null; // Неизвестная команда — пусть executor разбирается
            }

            string exportDir = task.CommandText == "DWG"
                ? Path.Combine(baseDir, folderName, revitFileName)
                : Path.Combine(baseDir, folderName);

            var sourceFile = new FileInfo(task.FilePath);
            if (!sourceFile.Exists)
            {
                return null; // Файл не найден — пусть executor выдаст ошибку
            }

            DateTime sourceModified = sourceFile.LastWriteTimeUtc;
            DateTime cutoff = DateTime.UtcNow.AddDays(-9);

            if (task.CommandText == "DWG")
            {
                // DWG: каждый .dwg в папке должен быть свежим
                var exportDirInfo = new DirectoryInfo(exportDir);
                if (!exportDirInfo.Exists)
                {
                    return null;
                }

                FileInfo[] dwgFiles = exportDirInfo.GetFiles("*.dwg");
                if (dwgFiles.Length == 0)
                {
                    return null;
                }

                foreach (FileInfo dwg in dwgFiles)
                {
                    if (dwg.LastWriteTimeUtc < sourceModified || dwg.LastWriteTimeUtc < cutoff)
                    {
                        return null;
                    }
                }

                logger.LogInformation("Output is already up-to-date: {Count} DWG files in {Dir}",
                    dwgFiles.Length, PathNormalizer.SanitizeForLog(exportDir));
                return ResultFile.Done(exportDir);
            }
            else
            {
                // PDF или NWC: одиночный файл
                string extension = task.CommandText == "PDF" ? ".pdf" : ".nwc";
                string outputPath = Path.Combine(exportDir, $"{revitFileName}{extension}");

                var outputFile = new FileInfo(outputPath);
                if (!outputFile.Exists)
                {
                    return null;
                }

                if (outputFile.LastWriteTimeUtc < sourceModified)
                {
                    logger.LogInformation("Output is stale: {Path} modified {Modified}, source modified {SourceModified}",
                        PathNormalizer.SanitizeForLog(outputPath),
                        outputFile.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                        sourceModified.ToString("yyyy-MM-dd HH:mm:ss"));
                    return null;
                }

                if (outputFile.LastWriteTimeUtc < cutoff)
                {
                    logger.LogInformation("Output is too old: {Path} from {Modified}",
                        PathNormalizer.SanitizeForLog(outputPath),
                        outputFile.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss"));
                    return null;
                }

                logger.LogInformation("Output is already up-to-date: {Path}",
                    PathNormalizer.SanitizeForLog(outputPath));
                return ResultFile.Done(outputPath);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Любая ошибка при проверке (кривой путь, нет прав) — не блокируем экспорт.
            logger.LogWarning(ex, "Freshness check failed, falling through to normal export");
            return null;
        }
    }

    /// <summary>Пытается удалить входной TaskFile. Сбой не прерывает выполнение (лог как warning).</summary>
    private static void TryDeleteTaskFile(string? taskFilePath, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(taskFilePath))
        {
            return;
        }

        try
        {
            File.Delete(taskFilePath);
            logger.LogInformation("Task file deleted: {Path}", taskFilePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Failed to delete task file: {Path}", taskFilePath);
        }
    }
}
