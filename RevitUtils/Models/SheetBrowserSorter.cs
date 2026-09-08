using CommonUtils.Helpers;
using System.Globalization;

namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    private readonly List<string> _folderPath;

    private SheetBrowserSortKey(List<string> folderPath, string? sortText)
    {
        _folderPath = folderPath;
        SortText = sortText;
    }

    public IReadOnlyList<string> FolderPath => _folderPath;
    public string? SortText { get; }

    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText) =>
        new(NormalizeFolderPath(folderPath), sortText);

    private static List<string> NormalizeFolderPath(IEnumerable<string> folderPath)
    {
        List<string> result = [];
        foreach (string folder in folderPath)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                continue;
            }

            result.Add(folder.Trim());
        }

        return result;
    }

    internal static int CompareFolderPath(SheetBrowserSortKey left, SheetBrowserSortKey right)
    {
        List<string> leftPath = left._folderPath;
        List<string> rightPath = right._folderPath;
        int count = Math.Min(leftPath.Count, rightPath.Count);

        for (int i = 0; i < count; i++)
        {
            int comparison = NaturalStringComparer.Instance.Compare(leftPath[i], rightPath[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return leftPath.Count.CompareTo(rightPath.Count);
    }
}

public static class SheetBrowserSorter
{
    // Эквивалент ^[\s\p{Nd}]*\p{L}[\p{L}\p{Nd}\s]*$ без Regex (tes-link net8).
    public static bool RejectsExport(string folderName)
    {
        if (string.IsNullOrEmpty(folderName))
        {
            return true;
        }

        bool hasLetter = false;
        foreach (char c in folderName)
        {
            if (char.IsLetter(c))
            {
                hasLetter = true;
                continue;
            }

            if (!char.IsWhiteSpace(c) && !IsDecimalDigit(c))
            {
                return true;
            }
        }

        return !hasLetter;
    }

    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, SheetBrowserSortKey> keySelector, bool descending = false)
    {
        var list = new List<T>(items);
        if (list.Count > 1)
        {
            list.Sort((left, right) => Compare(keySelector(left), keySelector(right), descending));
        }

        return list;
    }

    private static int Compare(SheetBrowserSortKey left, SheetBrowserSortKey right, bool descending = false)
    {
        int folderComparison = SheetBrowserSortKey.CompareFolderPath(left, right);
        if (folderComparison != 0)
        {
            return folderComparison;
        }

        int leafComparison = NaturalStringComparer.Instance.Compare(left.SortText, right.SortText);
        return descending ? -leafComparison : leafComparison;
    }

    private static bool IsDecimalDigit(char c) =>
        char.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber;
}
