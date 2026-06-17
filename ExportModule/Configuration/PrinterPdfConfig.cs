namespace ExportModule.Configuration;

/// <summary>
/// Настройки PDF-экспорта через виртуальный принтер.
/// Принтер выбирается динамически через <c>VirtualPrinterQueue</c>.
/// </summary>
public sealed class PrinterPdfConfig
{
    /// <summary>Продолжать ли экспорт остальных листов при ошибке.</summary>
    public bool ContinueOnError { get; set; }

    /// <summary>Допуск (в мм) при определении формата.</summary>
    public int SheetSizeTolerance { get; set; } = 5;
}
