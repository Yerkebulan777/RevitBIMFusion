using Autodesk.Revit.DB;

namespace RevitUtils.Models;

public class SheetModel(ElementId elementId)
{
    public ElementId ElementId { get; } = elementId;
    public ElementId SheetId { get; } = elementId;
    public string SheetNumber { get; set; } = string.Empty;
    public required string SheetName { get; set; }
    public required string OrganizationGroupName { get; set; }
    public SheetBrowserSortKey BrowserSortKey { get; set; } = SheetBrowserSortKey.Empty;
    public bool IsBrowserDescending { get; set; }
    public PageOrientationType Orientation { get; set; }
    public double DigitalSheetNumber { get; set; }
    public bool IsColorEnabled { get; set; }
    public double HeightInMm { get; set; }
    public double WidthInMm { get; set; }
    public bool IsSuccessfully { get; set; }
    public string? RevitFilePath { get; set; }
    public string? TempFilePath { get; set; }
    public double MinSideMm { get; set; }
    public double MaxSideMm { get; set; }

    public SheetBrowserSortKey GetEffectiveSortKey() =>
        BrowserSortKey.IsExplicit
            ? BrowserSortKey
            : SheetBrowserSortKey.FromText([OrganizationGroupName], SheetNumber, 0);
}
