using Autodesk.Revit.DB;

namespace ExportModule.Configuration;

/// <summary>
/// Настройки PDF-экспорта через виртуальный принтер.
/// </summary>
public sealed class PrinterPdfConfig
{
    /// <summary>Имя PDF-принтера (например, "PDF24").</summary>
    public string PrinterName { get; set; } = string.Empty;

    /// <summary>Цветная печать (false = ч/б).</summary>
    public bool UseColor { get; set; } = true;

    /// <summary>Формат бумаги (fallback).</summary>
    public PaperFormat PaperFormat { get; set; } = PaperFormat.A3;

    /// <summary>Ориентация страницы (fallback).</summary>
    public PageOrientationType Orientation { get; set; } = PageOrientationType.Landscape;

    /// <summary>Разрешение печати (DPI).</summary>
    public int Dpi { get; set; } = 300;

    /// <summary>Продолжать ли экспорт остальных листов при ошибке.</summary>
    public bool ContinueOnError { get; set; }

    /// <summary>Каталог для временных файлов. По умолчанию %TEMP%.</summary>
    public string? TempDirectory { get; set; }

    /// <summary>Добавлять закладки в финальный PDF.</summary>
    public bool AddBookmarks { get; set; } = true;

    /// <summary>Автоопределение формата листа по рамке.</summary>
    public bool AutoDetectSheetFormat { get; set; } = true;

    /// <summary>Допуск (в мм) при определении формата.</summary>
    public int SheetSizeToleranceMm { get; set; } = 5;
}

/// <summary>Формат бумаги для печати.</summary>
public enum PaperFormat
{
    A0,
    A1,
    A2,
    A3,
    A4,
    Letter,
    Tabloid
}
