namespace RevitUtils.Models;

public sealed class SheetBrowserSortKey
{
    private SheetBrowserSortKey(
        IReadOnlyList<string> folderPath,
        string? sortText,
        double? sortNumber,
        bool isExplicit)
    {
        FolderPath = folderPath;
        SortText = sortText;
        SortNumber = sortNumber;
        IsExplicit = isExplicit;
    }

    public static SheetBrowserSortKey Empty { get; } = new([], null, null, false);

    public IReadOnlyList<string> FolderPath { get; }
    public string? SortText { get; }
    public double? SortNumber { get; }
    public bool IsExplicit { get; }

    public static SheetBrowserSortKey FromText(IEnumerable<string> folderPath, string? sortText) => new(NormalizeFolderPath(folderPath), sortText, null, true);

    public static SheetBrowserSortKey FromNumber(IEnumerable<string> folderPath, double sortNumber) => new(NormalizeFolderPath(folderPath), null, sortNumber, true);

    private static IReadOnlyList<string> NormalizeFolderPath(IEnumerable<string> folderPath)
    {
        return folderPath
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .ToArray();
    }
}
