using System.Globalization;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private const int DefaultMaxNameLength = 100;
    private static readonly HashSet<char> _invalidFileNameChars = ['"', '<', '>', '|', ':', '*', '?', '\\', '/'];


    public static string BuildSheetExportName(string sectionName, string sheetNumber, string sheetName) =>
        $"Лист-{sectionName}-{sheetNumber} - {sheetName}".GetSafeFileName();


    private const string ProjectSectionParameterName = "BI_штамп_раздел_проекта";
    private const int MaxSectionLength = 30;

    /// <summary>
    /// Значение раздела проекта: сначала параметр с точным именем <see cref="ProjectSectionParameterName"/>, затем любой,
    /// в имени которого есть «раздел» и «проект» (по алфавиту имён — порядок не зависит от Revit). Берётся первое непустое,
    /// длина ограничена <see cref="MaxSectionLength"/>, чтобы не вытеснять номер листа из имени. Иначе null.
    /// </summary>
    public static string? PickProjectSectionValue(IEnumerable<(string Name, string? Value)> stringParameters) =>
        stringParameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value)
                     && p.Name.Contains("раздел", StringComparison.OrdinalIgnoreCase)
                     && p.Name.Contains("проект", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => !p.Name.Equals(ProjectSectionParameterName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Value!.Trim())
            .Select(value => value.Length > MaxSectionLength ? value[..MaxSectionLength].TrimEnd() : value)
            .FirstOrDefault();


    public static string TrimUserNameSuffix(this string fileName, string? userName)
    {
        if (!string.IsNullOrWhiteSpace(userName))
        {
            string suffix = $"_{userName}";

            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^suffix.Length];
            }
        }

        return fileName;
    }


    public static string GetSafeFileName(this string text, int maxLength = DefaultMaxNameLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Text must not be null or empty.");
        }

        string filtered = string.Concat(text.Where(IsSafeFileNameChar));
        return NormalizeLength(filtered.AsSpan().Trim().TrimEnd('.').ToString(), maxLength);
    }

    private static bool IsSafeFileNameChar(char c) =>
        !_invalidFileNameChars.Contains(c)
        && c is not (',' or ';' or '=')
        && !char.IsControl(c)
        && CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Surrogate);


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
