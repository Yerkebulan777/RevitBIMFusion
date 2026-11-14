using System.Globalization;

namespace CommonUtils.Helpers;

public static class StringHelper
{
    private const int DefaultMaxNameLength = 100;
    private static readonly HashSet<char> _invalidFileNameChars = ['"', '<', '>', '|', ':', '*', '?', '\\', '/'];


    public static string BuildSheetExportName(string sectionName, string sheetNumber, string sheetName) =>
        $"Лист-{sectionName}-{sheetNumber} - {sheetName}".GetSafeFileName();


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
