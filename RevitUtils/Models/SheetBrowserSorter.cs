namespace RevitUtils.Models;

public static class SheetBrowserSorter
{
    public static List<T> SortByBrowserOrder<T>(
        IEnumerable<T> items,
        Func<T, SheetBrowserSortKey> keySelector,
        bool descending = false)
    {
        if (items == null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        if (keySelector == null)
        {
            throw new ArgumentNullException(nameof(keySelector));
        }

        List<IndexedItem<T>> sortedItems = items
            .Select((item, index) => new IndexedItem<T>(item, index))
            .ToList();

        sortedItems.Sort((left, right) =>
        {
            int comparison = CompareKeys(keySelector(left.Item), keySelector(right.Item), descending);
            return comparison != 0 ? comparison : left.Index.CompareTo(right.Index);
        });

        return sortedItems.Select(item => item.Item).ToList();
    }

    private static int CompareKeys(SheetBrowserSortKey leftKey, SheetBrowserSortKey rightKey, bool descending)
    {
        int folderComparison = CompareFolderPath(leftKey.FolderPath, rightKey.FolderPath);

        if (folderComparison != 0)
        {
            return folderComparison;
        }

        int leafComparison = CompareLeafValue(leftKey, rightKey);

        if (descending)
        {
            leafComparison = -leafComparison;
        }

        return leafComparison != 0
            ? leafComparison
            : leftKey.FallbackOrder.CompareTo(rightKey.FallbackOrder);
    }

    private static int CompareFolderPath(IReadOnlyList<string> leftPath, IReadOnlyList<string> rightPath)
    {
        int count = Math.Min(leftPath.Count, rightPath.Count);

        for (int i = 0; i < count; i++)
        {
            int comparison = string.Compare(leftPath[i], rightPath[i], StringComparison.CurrentCultureIgnoreCase);

            if (comparison != 0)
            {
                return comparison;
            }
        }

        return leftPath.Count.CompareTo(rightPath.Count);
    }

    private static int CompareLeafValue(SheetBrowserSortKey leftKey, SheetBrowserSortKey rightKey)
    {
        if (leftKey.SortNumber.HasValue && rightKey.SortNumber.HasValue)
        {
            return leftKey.SortNumber.Value.CompareTo(rightKey.SortNumber.Value);
        }

        string leftText = leftKey.SortText ?? leftKey.SortNumber?.ToString() ?? string.Empty;
        string rightText = rightKey.SortText ?? rightKey.SortNumber?.ToString() ?? string.Empty;

        return string.Compare(leftText, rightText, StringComparison.CurrentCultureIgnoreCase);
    }

    private sealed class IndexedItem<TItem>(TItem item, int index)
    {
        public TItem Item { get; } = item;
        public int Index { get; } = index;
    }
}
