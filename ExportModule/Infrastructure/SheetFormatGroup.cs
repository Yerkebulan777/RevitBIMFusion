using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace ExportModule.Infrastructure;

/// <summary>Группа листов с одинаковым форматом, ориентацией и цветностью.</summary>
public sealed record SheetFormatGroup
{
    /// <summary>Имя формата (например, A4, A3, Custom 297 x 210).</summary>
    public required string FormatName { get; init; }

    /// <summary>Ширина в мм (короткая сторона).</summary>
    public required double MinSideMm { get; init; }

    /// <summary>Высота в мм (длинная сторона).</summary>
    public required double MaxSideMm { get; init; }

    /// <summary>Ориентация страницы.</summary>
    public required PageOrientationType Orientation { get; init; }

    /// <summary>Листы группы.</summary>
    public List<SheetModel> Sheets { get; init; } = [];
}
