using System.Globalization;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private const int DefaultMaxNameLength = 100;
    private const int MaxSheetExportNameLength = 125;
    private const int MaxRevitFilePrefixLength = 25;

    private static readonly HashSet<char> _invalidFileNameChars = [.. Path.GetInvalidFileNameChars()];


    /// <summary>Стандарт имени листа при экспорте DWG/PDF: "[Имя файла] - Лист-[№] - [Имя листа]".
    /// Имя файла длиннее 25 символов игнорируется. Имя очищается до допустимых
    /// для Autodesk/Windows/принтера символов и ограничено 125 символами
    /// (обрезка по последнему пробелу с "...").</summary>
    public static string BuildSheetExportName(string revitFileName, string sheetNumber, string sheetName)
    {
        string prefix = revitFileName.Length <= MaxRevitFilePrefixLength ? $"{revitFileName} - " : string.Empty;

        return $"{prefix}Лист-{sheetNumber} - {sheetName}"
            .GetSafeFileName(MaxSheetExportNameLength);
    }


    /// <summary>Вырезает из имени файла суффикс "_{имя пользователя}" — так Revit называет локальный файл
    /// общей модели. Сравнение без учёта регистра.</summary>
    public static string TrimUserNameSuffix(this string fileName, string? userName)
    {
        if (string.IsNullOrEmpty(fileName) || string.IsNullOrWhiteSpace(userName))
        {
            return fileName;
        }

        string suffix = $"_{userName}";

        return fileName.Length > suffix.Length && fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? fileName[..^suffix.Length]
            : fileName;
    }


    /// <summary>Имя файла экспорта: имя центральной модели (общая модель); недоступна —
    /// имя локального файла без суффикса "_{имя пользователя}".</summary>
    public static string BuildExportFileName(string localFilePath, string? centralModelPath, string? revitUsername)
    {
        return !string.IsNullOrWhiteSpace(centralModelPath)
            ? Path.GetFileNameWithoutExtension(centralModelPath)
            : Path.GetFileNameWithoutExtension(localFilePath).TrimUserNameSuffix(revitUsername);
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
