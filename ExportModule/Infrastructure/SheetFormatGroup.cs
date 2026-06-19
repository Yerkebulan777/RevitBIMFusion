using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace ExportModule.Infrastructure;

/// <summary>Группа листов с одинаковым форматом, ориентацией и цветностью.</summary>
public sealed class SheetFormatGroup
{
    /// <summary>Имя формата (например, A4, A3, Custom 297 x 210).</summary>
    public string FormatName { get; set; } = string.Empty;

    /// <summary>Ширина в мм (короткая сторона).</summary>
    public double MinSideMm { get; set; }

    /// <summary>Высота в мм (длинная сторона).</summary>
    public double MaxSideMm { get; set; }

    /// <summary>Ориентация страницы.</summary>
    public PageOrientationType Orientation { get; set; }

    /// <summary>Цветная печать.</summary>
    public bool IsColorEnabled { get; set; }

    /// <summary>Листы группы.</summary>
    public List<SheetModel> Sheets { get; set; } = [];
}
