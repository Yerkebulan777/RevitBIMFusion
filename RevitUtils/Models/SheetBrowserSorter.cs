using CommonUtils.Helpers;
using System.Text.RegularExpressions;

namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    private SheetBrowserSortKey(IReadOnlyList<string> folderPath, string? sortText)
    {
        FolderPath = folderPath;
        SortText = sortText;
    }

    public IReadOnlyList<string> FolderPath { get; }
    public string? SortText { get; }

    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText) =>
        new(NormalizeFolderPath(folderPath), sortText);

    private static IReadOnlyList<string> NormalizeFolderPath(IEnumerable<string> folderPath) => [.. folderPath.Where(folder => !string.IsNullOrWhiteSpace(folder)).Select(folder => folder.Trim())];
}

public static class SheetBrowserSorter
{
    // WHY: [GeneratedRegex] только net7+ и partial; net47/net48 → CS0246/CS8795.
    private static readonly Regex _exportableFolderName = new(
        @"^[\s\p{Nd}]*\p{L}[\p{L}\p{Nd}\s]*$",
        RegexOptions.CultureInvariant);

    public static bool RejectsExport(string folderName) => !_exportableFolderName.IsMatch(folderName);

    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, SheetBrowserSortKey> keySelector, bool descending = false) => [.. items.OrderBy(keySelector, Comparer<SheetBrowserSortKey>.Create((left, right) => Compare(left, right, descending)))];

    private static int Compare(SheetBrowserSortKey left, SheetBrowserSortKey right, bool descending = false)
    {
        int folderComparison = CompareFolderPath(left.FolderPath, right.FolderPath);
        if (folderComparison != 0)
        {
            return folderComparison;
        }

        int leafComparison = NaturalStringComparer.Instance.Compare(left.SortText, right.SortText);
        return descending ? -leafComparison : leafComparison;
    }

    private static int CompareFolderPath(IReadOnlyList<string> leftPath, IReadOnlyList<string> rightPath)
    {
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
