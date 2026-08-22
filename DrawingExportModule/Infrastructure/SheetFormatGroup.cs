using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace DrawingExportModule.Infrastructure;

/// <summary>Группа листов с одинаковым форматом, ориентацией и цветностью.</summary>
public sealed record SheetFormatGroup
{
    /// <summary>Канонический формат группы.</summary>
    public required SheetFormat Format { get; init; }

    /// <summary>Ориентация страницы.</summary>
    public required PageOrientationType Orientation { get; init; }

    /// <summary>Листы группы.</summary>
    public List<SheetModel> Sheets { get; init; } = [];
}
