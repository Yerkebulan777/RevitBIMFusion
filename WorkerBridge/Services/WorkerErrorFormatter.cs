using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;

namespace WorkerBridge.Services;

/// <summary>Формирует короткое, понятное пользователю сообщение об ошибке для Telegram.</summary>
public static class WorkerErrorFormatter
{
    /// <summary>Берёт категорию из типа исключения и место первой строки stack trace.
    /// Полный stack trace при этом сохраняется отдельно (ResultFile.ErrorDetails).</summary>
    public static string FormatUserError(Exception ex)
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
        FileNotFoundException => "Файл не найден",
        DirectoryNotFoundException => "Папка не найдена",
        UnauthorizedAccessException => "Нет доступа",
        SecurityException => "Нет доступа",
        InvalidOperationException => "Сбой настройки",
        IOException => "Ошибка ввода-вывода",
        PlatformNotSupportedException => "Платформа не поддерживается",
        OperationCanceledException => "Операция отменена",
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
            if (frame is null)
            {
                continue;
            }

            MethodBase? method = frame.GetMethod();
            if (method is null)
            {
                continue;
            }

            // Пропускаем системные/инфраструктурные фреймы, чтобы не светить их пользователю.
            string? declType = method.DeclaringType?.FullName;
            if (string.IsNullOrEmpty(declType))
            {
                continue;
            }

            if (declType!.StartsWith("System.", StringComparison.Ordinal))
            {
                continue;
            }

            if (declType!.StartsWith("Microsoft.", StringComparison.Ordinal))
            {
                continue;
            }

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
