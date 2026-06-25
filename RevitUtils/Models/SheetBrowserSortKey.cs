namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    private SheetBrowserSortKey(IReadOnlyList<string> folderPath, string? sortText, double? sortNumber)
    {
        FolderPath = folderPath;
        SortText = sortText;
        SortNumber = sortNumber;
    }

    public static SheetBrowserSortKey Empty { get; } = new([], null, null);

    public IReadOnlyList<string> FolderPath { get; }
    public string? SortText { get; }
    public double? SortNumber { get; }

    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText) => new(NormalizeFolderPath(folderPath), sortText, null);

    public static SheetBrowserSortKey FromNumber(IEnumerable<string> folderPath, double sortNumber)
    {
        return new(NormalizeFolderPath(folderPath), null, sortNumber);
    }

    private static IReadOnlyList<string> NormalizeFolderPath(IEnumerable<string> folderPath)
    {
        return folderPath
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .ToArray();
    }
}
