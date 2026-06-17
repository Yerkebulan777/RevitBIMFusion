using Autodesk.Revit.DB;

namespace ExportModule.Configuration;

/// <summary>
/// Настройки PDF-экспорта через виртуальный принтер.
/// </summary>
public sealed class PrinterPdfConfig
{
    /// <summary>Имя PDF-принтера.</summary>
    public string PrinterName { get; set; } = string.Empty;

    /// <summary>Продолжать ли экспорт остальных листов при ошибке.</summary>
    public bool ContinueOnError { get; set; }

    /// <summary>Каталог для временных файлов. По умолчанию %TEMP%.</summary>
    public string? TempDirectory { get; set; }

    /// <summary>Допуск (в мм) при определении формата.</summary>
    public int SheetSizeTolerance { get; set; } = 5;
}

