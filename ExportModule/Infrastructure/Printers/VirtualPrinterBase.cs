using System.ComponentModel;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure.Printers;

internal abstract class VirtualPrinterBase
{
    public abstract string PrinterName { get; }

    public bool IsInstalled()
    {
        if (string.IsNullOrWhiteSpace(PrinterName))
        {
            return false;
        }

        try
        {
            return new SysPrinterSettings { PrinterName = PrinterName }.IsValid;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Настраивает реестр принтера для headless-экспорта (без диалогов).</summary>
    public abstract void Initialize(string outputDirectory);

    /// <summary>Восстанавливает настройки реестра по умолчанию.</summary>
    public abstract void Restore();
}
