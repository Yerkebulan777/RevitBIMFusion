using System.Diagnostics;
using System.Reflection;
using System.Security;

namespace CommonUtils.Helpers;

/// <summary>Формирует короткое, понятное пользователю сообщение об ошибке для Telegram.</summary>
public static class ErrorFormatter
{
    /// <summary>
    /// Формат: <c>{полный путь к .rvt}: {категория} — {причина}</c>.
    /// Без пути: <c>{категория} — {причина}</c>.
    /// </summary>
    public static string FormatUserError(Exception ex, string? revitFilePath = null)
    {
        (string category, string cause) = Describe(ex);
        return WithFilePath(revitFilePath, $"{category} — {cause}");
    }

    /// <summary>Добавляет полный путь к .rvt в начало сообщения, если его ещё нет.</summary>
    public static string WithFilePath(string? revitFilePath, string message)
    {
        if (string.IsNullOrWhiteSpace(revitFilePath) || string.IsNullOrWhiteSpace(message))
        {
            return message;
        }

        string path = revitFilePath!;

        if (message.StartsWith(path, StringComparison.OrdinalIgnoreCase))
        {
            return message;
        }

        return $"{path}: {message}";
    }

    private static (string Category, string Cause) Describe(Exception ex)
    {
        string raw = ex.Message ?? string.Empty;

        if (IsInvalidLinkReference(raw))
        {
            return ("Ошибка связей модели", "элемент связи недействителен (удалён или повреждён)");
        }

        if (IsElementIteratorConflict(raw))
        {
            return ("Ошибка связей модели", "конфликт при обработке связей (модель изменена во время обхода элементов)");
        }

        string category = ClassifyError(ex);
        string cause = BuildCause(ex, raw);
        return (category, cause);
    }

    private static string BuildCause(Exception ex, string raw)
    {
        string? location = ExtractOurLocation(ex);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return location is null ? "неизвестная причина" : $"в {location}";
        }

        return location is null ? Truncate(raw) : $"{Truncate(raw)} (в {location})";
    }

    private static bool IsInvalidLinkReference(string message) =>
        ContainsIgnoreCase(message, "referenced object is not valid");

    private static bool IsElementIteratorConflict(string message) =>
        ContainsIgnoreCase(message, "iterator cannot proceed")
        || ContainsIgnoreCase(message, "changes made to the Element table");

    private static bool ContainsIgnoreCase(string haystack, string needle) =>
        haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string Truncate(string text, int maxLen = 240)
    {
        string trimmed = text.Trim();
        if (trimmed.Length <= maxLen)
        {
            return trimmed;
        }

        return trimmed.Substring(0, maxLen - 1) + "…";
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

    /// <summary>Извлекает первое место в нашем коде (не System/Microsoft/Autodesk).</summary>
    private static string? ExtractOurLocation(Exception ex)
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

            string? declType = method.DeclaringType?.FullName;

            if (declType is null || declType.Length == 0)
            {
                continue;
            }

            if (IsInfrastructureType(declType))
            {
                continue;
            }

            string? fileName = frame.GetFileName();
            int line = frame.GetFileLineNumber();
            return fileName is null || fileName.Length == 0
                ? $"{declType}.{method.Name}"
                : $"{declType}.{method.Name} ({Path.GetFileName(fileName)}:{line})";
        }

        return null;
    }

    private static bool IsInfrastructureType(string declType) =>
        declType.StartsWith("System.", StringComparison.Ordinal)
        || declType.StartsWith("Microsoft.", StringComparison.Ordinal)
        || declType.StartsWith("Autodesk.", StringComparison.Ordinal);
}
