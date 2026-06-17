using Autodesk.Revit.DB;
using RevitUtils.Models;

namespace ExportModule.Infrastructure;

/// <summary>
/// Группа листов с одинаковым физическим форматом бумаги, ориентацией и цветностью.
/// Используется для печати по группам: каждая группа печатается отдельным заданием
/// с собственным <c>PrintSetting</c> (PaperSize + PageOrientation + ColorDepth).
/// <para>
/// Источник паттерна: <c>RevitBIMTool/Utils/ExportPDF/SheetFormatGroup.cs</c>.
/// </para>
/// </summary>
public sealed class SheetFormatGroup
{
    /// <summary>
    /// Имя формата для логов и поиска PaperSize.
    /// Для ISO-форматов — <c>"A4"</c>, <c>"A3"</c> и т.д.
    /// Для нестандартных — <c>"Custom 297 x 210"</c>.
    /// </summary>
    public string FormatName { get; set; } = string.Empty;

    /// <summary>
    /// Ширина в мм (нормализованная: short side).
    /// </summary>
    public double MinSideMm { get; set; }

    /// <summary>
    /// Высота в мм (нормализованная: long side).
    /// </summary>
    public double MaxSideMm { get; set; }

    /// <summary>
    /// Ориентация страницы — определяется автоматически по соотношению сторон.
    /// </summary>
    public PageOrientationType Orientation { get; set; }

    /// <summary>
    /// Цветная печать. Значение наследуется из <see cref="RevitUtils.Models.SheetModel.IsColorEnabled"/>
    /// первого листа группы.
    /// </summary>
    public bool IsColorEnabled { get; set; }

    /// <summary>
    /// Листы, принадлежащие данному формату.
    /// </summary>
    public List<SheetModel> Sheets { get; set; } = [];
}
