using System.Globalization;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private const int DefaultMaxNameLength = 100;
    // Запрещённые в имени файла Windows (Path.GetInvalidFileNameChars() на Windows; управляющие режет char.IsControl).
    // Явно, а не от ОС: файлы экспорта — для Windows, имя не должно зависеть от того, где оно собрано.
    private static readonly HashSet<char> _invalidFileNameChars = ['"', '<', '>', '|', ':', '*', '?', '\\', '/'];


    /// <summary>Формирует безопасное имя листа для экспорта PDF/DWG.</summary>
    public static string BuildSheetExportName(string sectionName, string sheetNumber, string sheetName) =>
        $"Лист-{sectionName}-{sheetNumber} - {sheetName}".GetSafeFileName();


    /// <summary>Вырезает из имени файла суффикс "_{имя пользователя}" — так Revit называет локальный файл
    /// общей модели. Сравнение без учёта регистра.</summary>
    public static string TrimUserNameSuffix(this string fileName, string? userName)
    {
        if (!string.IsNullOrWhiteSpace(userName))
        {
            string suffix = $"_{userName}";

            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                // Remove the suffix
                return fileName[..^suffix.Length];
            }
        }

        return fileName;
    }


    /// <summary>Санитайзер имени файла: Windows-недопустимые символы, Autodesk-недопустимые</summary>
    /// для DWG-экспорта (",", ";", "="), управляющие и не-кодируемые в UTF-8 символы
    /// (Format/Surrogate — рассинхрон с драйвером принтера). Обрезает пробелы
    /// и завершающие точки. Бросает <see cref="ArgumentException"/>, если вход или результат пустой.</summary>
    public static string GetSafeFileName(this string text, int maxLength = DefaultMaxNameLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Text must not be null or empty.");
        }

        int written = 0;

        char[] buffer = new char[text.Length];

        for (int idx = 0; idx < text.Length; idx++)
        {
            char c = text[idx];

            if (_invalidFileNameChars.Contains(c)
                || c is ',' or ';' or '='
                || char.IsControl(c)
                || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate)
            {
                continue;
            }

            buffer[written++] = c;
        }

        ReadOnlySpan<char> result = buffer.AsSpan(0, written).Trim().TrimEnd('.');

        return NormalizeLength(result.ToString(), maxLength);

    }


    /// <summary>Обрезает строку до <paramref name="lengthIndex"/> символов включительно:
    /// по последнему пробелу с суффиксом "...", при отсутствии пробела — жёстко с "...".</summary>
    public static string NormalizeLength(this string textLine, int lengthIndex = DefaultMaxNameLength)
    {
        if (string.IsNullOrEmpty(textLine) || textLine.Length <= lengthIndex)
        {
            return textLine;
        }

        int spaceIndex = textLine.LastIndexOf(' ', lengthIndex - 3);
        int cutIndex = spaceIndex > 0 ? spaceIndex : lengthIndex - 3;

        return $"{textLine[..cutIndex]}...";
    }



}
