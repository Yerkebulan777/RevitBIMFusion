using Autodesk.Revit.DB;

namespace RevitUtils.Models
{
    public record SheetModel(ElementId ElementId)
    {
        public readonly ElementId SheetId = ElementId;
        public required string SheetName { get; init; }
        public required string OrganizationGroupName { get; init; }
        public required PageOrientationType Orientation { get; init; }
        public required double DigitalSheetNumber { get; init; }
        public required bool IsColorEnabled { get; init; }
        public required double HeightInMm { get; init; }
        public required double WidthInMm { get; init; }
        public bool IsSuccessfully { get; set; }
        public string? RevitFilePath { get; set; }
        public string? TempFilePath { get; set; }


    }
}
