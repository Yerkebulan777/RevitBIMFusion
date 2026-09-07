using CommonUtils.Helpers;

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
    public static bool RejectsExport(string folderName)
    {
        bool hasLetter = false;

        foreach (char ch in folderName)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            if (ch == '#')
            {
                return true;
            }

            if (char.IsLetter(ch))
            {
                hasLetter = true;
            }
        }

        return !hasLetter;
    }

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
