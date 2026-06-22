using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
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
                // Неверный JSON, недостающее поле, неожиданный сбой в исполнителе.Execute — всё
                // приземляется здесь. Формируем ResultFile.Failed со структурированным сообщением
                // (errorMessage — короткое, для Telegram) и полным stack trace (errorDetails — для дебага).
                // Для TypeInitializationException (например, PerTypeValues`1 на плохом
                // System.Runtime.CompilerServices.Unsafe binding) runtime-generated
                // сообщение просто «Инициализатор типа для 'X' создал исключение.»,
                // а реальная причина (MissingMethodException / FileLoadException) скрыта
                // в InnerException. Разворачиваем её явно, чтобы Telegram-бот показал
                // реальную коренную причину, а не голое «TypeInitializationException».
                logger.LogError(ex, "Execution failed for task {Path}", taskFilePath);

                Exception rootCause = ex is TypeInitializationException && ex.InnerException is not null
                    ? ex.InnerException
                    : ex;

                string errorMessage = FormatUserError(rootCause);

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

    /// <summary>
    /// Формирует короткое, понятное пользователю сообщение об ошибке для Telegram.
    /// Берёт категорию из типа исключения и место первой строки stack trace.
    /// Полный stack trace при этом сохраняется в ResultFile.ErrorDetails.
    /// </summary>
    private static string FormatUserError(Exception ex)
    {
        string category = ClassifyError(ex);
        string location = ExtractLocation(ex) ?? "неизвестно";

        return string.IsNullOrWhiteSpace(ex.Message)
            ? $"{category} в {location}"
            : $"{category} в {location}: {ex.Message}";
    }

    /// <summary>Маппит тип исключения в человекочитаемую категорию.</summary>
    private static string ClassifyError(Exception ex) => ex switch
    {
        // Конкретные типы идут первыми — иначе базовый IOException их перекроет (CS8510).
        System.IO.FileNotFoundException => "Файл не найден",
        System.IO.DirectoryNotFoundException => "Папка не найдена",
        UnauthorizedAccessException => "Нет доступа",
        SecurityException => "Нет доступа",
        InvalidOperationException => "Сбой настройки",
        System.IO.IOException => "Ошибка ввода-вывода",
        System.PlatformNotSupportedException => "Платформа не поддерживается",
        Autodesk.Revit.Exceptions.OperationCanceledException => "Операция отменена",
        ArgumentException => "Некорректные аргументы",
        _ => "Сбой экспорта",
    };

    /// <summary>Извлекает первое осмысленное имя метода/файла из stack trace.</summary>
    private static string? ExtractLocation(Exception ex)
    {
        StackTrace st = new(ex, fNeedFileInfo: true);
        for (int i = 0; i < st.FrameCount; i++)
        {
            StackFrame? frame = st.GetFrame(i);
            if (frame is null) continue;
            MethodBase? method = frame.GetMethod();
            if (method is null) continue;

            // Пропускаем системные/инфраструктурные фреймы, чтобы не светить их пользователю.
            // null-forgiving после явной проверки — старый null-flow-анализатор net47
            // не распознаёт string.IsNullOrEmpty как достаточный, поэтому используем `!`.
            string? declType = method.DeclaringType?.FullName;
            if (string.IsNullOrEmpty(declType)) continue;
            if (declType!.StartsWith("System.", StringComparison.Ordinal)) continue;
            if (declType!.StartsWith("Microsoft.", StringComparison.Ordinal)) continue;

            string? fileName = frame.GetFileName();
            int line = frame.GetFileLineNumber();
            string loc = string.IsNullOrEmpty(fileName)
                ? $"{declType}.{method.Name}"
                : $"{declType}.{method.Name} ({Path.GetFileName(fileName!)}:{line})";
            return loc;
        }

        return null;
    }
}
