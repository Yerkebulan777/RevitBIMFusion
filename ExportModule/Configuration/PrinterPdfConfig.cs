using Autodesk.Revit.DB;

namespace ExportModule.Configuration;

/// <summary>
/// Конфигурация PDF-экспорта через виртуальный принтер.
/// <para>
/// Значения задаются в коде (дефолты в свойствах ниже). Чтобы переопределить —
/// отредактируй инициализатор <c>new PrinterPdfConfig() { ... }</c> в
/// </summary>
public sealed class PrinterPdfConfig
{
    /// <summary>
    /// Имя виртуального PDF-принтера. Должен быть установлен в системе.
    /// По умолчанию — встроенный в Windows 10+ "Microsoft Print to PDF".
    /// </summary>
    public string PrinterName { get; set; } = "Microsoft Print to PDF";

    /// <summary>Цветная печать. <c>false</c> = grayscale (меньше файлы, быстрее).</summary>
    public bool UseColor { get; set; } = true;

    /// <summary>
    /// Формат бумаги по умолчанию. Используется как fallback для листов без
    /// TitleBlock или когда создание custom paper size не удалось.
    /// Реальный размер per-sheet берётся из TitleBlock (Phase 2).
    /// </summary>
    public PaperFormat PaperFormat { get; set; } = PaperFormat.A3;

    /// <summary>
    /// Ориентация по умолчанию. Fallback аналогично <see cref="PaperFormat"/>.
    /// Per-sheet определяется автоматически (width &gt; height = Landscape).
    /// </summary>
    public PageOrientationType Orientation { get; set; } = PageOrientationType.Landscape;

    /// <summary>Разрешение печати (DPI). 300 = печатное качество.</summary>
    public int Dpi { get; set; } = 300;

    /// <summary>
    /// Продолжать ли экспорт остальных листов, если один упал.
    /// <c>false</c> = стоп на первой ошибке (текущее поведение DWG-процессора).
    /// <c>true</c> = собрать все ошибки, вернуть единый <c>Result.Failure</c>.
    /// </summary>
    public bool ContinueOnError { get; set; }

    /// <summary>
    /// Каталог для временных PDF-фрагментов (по листам). Если <c>null</c> —
    /// используется <c>%TEMP%</c>. Имена файлов включают GUID для изоляции
    /// параллельных процессов Revit.
    /// </summary>
    public string? TempDirectory { get; set; }

    /// <summary>
    /// Добавлять закладки (PDF outline) по номерам листов в финальном PDF.
    /// Действует только при <see cref="MergeToOnePdf"/> = <c>true</c>.
    /// </summary>
    public bool AddBookmarks { get; set; } = true;

    /// <summary>
    /// Склеивать ли все листы в один PDF. <c>true</c> = один файл на проект;
    /// <c>false</c> = по файлу на лист.
    /// </summary>
    public bool MergeToOnePdf { get; set; } = true;

    /// <summary>
    /// Автоопределение формата листа по TitleBlock (ШхВ) и группировка по формату.
    /// <c>true</c> = для каждой группы форматов (A4, A3, A2, A1, A0, Custom) устанавливается
    /// свой <c>PrintSetting</c> с правильным PaperSize. <c>false</c> = все листы печатаются
    /// с <see cref="PaperFormat"/> по умолчанию (старое поведение).
    /// </summary>
    public bool AutoDetectSheetFormat { get; set; } = true;

    /// <summary>
    /// Допуск (в мм) при сравнении фактического размера листа со стандартным ISO-форматом.
    /// Используется только при <see cref="AutoDetectSheetFormat"/> = <c>true</c>.
    /// </summary>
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
