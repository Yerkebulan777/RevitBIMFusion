namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    private SheetBrowserSortKey(
        IReadOnlyList<string> folderPath,
        string? sortText,
        double? sortNumber,
        int fallbackOrder,
        bool isExplicit)
    {
        FolderPath = folderPath;
        SortText = sortText;
        SortNumber = sortNumber;
        FallbackOrder = fallbackOrder;
        IsExplicit = isExplicit;
    }

    public static SheetBrowserSortKey Empty { get; } = new([], null, null, 0, false);

    public IReadOnlyList<string> FolderPath { get; }
    public string? SortText { get; }
    public double? SortNumber { get; }
    public int FallbackOrder { get; }
    public bool IsExplicit { get; }

    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText, int fallbackOrder)
    {
        return new SheetBrowserSortKey(NormalizeFolderPath(folderPath), sortText ?? string.Empty, null, fallbackOrder, true);
    }

    public static SheetBrowserSortKey FromNumber(IEnumerable<string> folderPath, double sortNumber, int fallbackOrder)
    {
        return new SheetBrowserSortKey(NormalizeFolderPath(folderPath), null, sortNumber, fallbackOrder, true);
    }

    private static IReadOnlyList<string> NormalizeFolderPath(IEnumerable<string> folderPath)
    {
        return folderPath
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .ToArray();
    }
}
