using CommonUtils.Helpers;

namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    public string? SortText { get; }
    private readonly List<string> _folderPath;

    private SheetBrowserSortKey(List<string> folderPath, string? sortText)
    {
        SortText = sortText;
        _folderPath = folderPath;
    }


    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText) => new(NormalizeFolderPath(folderPath), sortText);


    private static List<string> NormalizeFolderPath(IEnumerable<string> folderPath)
    {
        List<string> result = new(10);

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
    public static bool RejectsExport(string folderName)
    {
        if (string.IsNullOrEmpty(folderName))
        {
            return true;
        }

        // WHY: char.IsDigit == UnicodeCategory.DecimalDigitNumber (как было в IsDecimalDigit).
        return !folderName.Any(char.IsLetter)
            || folderName.Any(c => !char.IsLetter(c) && c is not ('.' or ',') && !char.IsWhiteSpace(c) && !char.IsDigit(c));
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


}
