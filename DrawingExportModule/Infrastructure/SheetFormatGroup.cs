using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace DrawingExportModule.Infrastructure;

public sealed record SheetFormatGroup
{
    public required SheetFormat Format { get; init; }

    public required PageOrientationType Orientation { get; init; }

    public List<SheetModel> Sheets { get; init; } = [];
}
