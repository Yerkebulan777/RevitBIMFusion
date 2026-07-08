using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter : VirtualPrinterBase
{
    private const string ServiceRoot = @"SOFTWARE\PDF24\Services\";

    public override string VirtualPrinterName { get; }
    internal string RegistryPath { get; }

    private Pdf24VirtualPrinter(string virtualPrinterName, string serviceName)
    {
        VirtualPrinterName = virtualPrinterName;
        RegistryPath = ServiceRoot + serviceName;
    }

    /// <summary>Принтер по умолчанию — PDF24 регистрирует его сервис как "PDF", а не "PDF24".</summary>
    internal static Pdf24VirtualPrinter Standard() => new("PDF24", serviceName: "PDF");

    /// <summary>Дополнительный принтер (PDF24-1, PDF24-2, ...) — сервис называется так же, как сам принтер.</summary>
    internal static Pdf24VirtualPrinter Numbered(string virtualPrinterName) => new(virtualPrinterName, virtualPrinterName);

    public override void Initialize(string outputDirectory)
    {
        using RegistryKey key = OpenKeyOrThrow(RegistryPath);

        key.SetValue("Handler", "autoSave");
        key.SetValue("AutoSaveDir", outputDirectory);
        key.SetValue("AutoSaveShowProgress", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOverwriteFile", 1, RegistryValueKind.DWord);
        key.SetValue("AutoSaveUseFileChooser", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOpenDir", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveProfile", "default/medium");
        key.SetValue("AutoSaveFilename", "$fileName");

        _logger.LogInformation("Configured {Printer} for export: outputDir={Dir}", VirtualPrinterName, outputDirectory);
    }

    public override void ResetToDefaults()
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        using RegistryKey? key = TryOpenKeyForRestore(RegistryPath);

        if (key is not null)
        {
            key.SetValue("AutoSaveDir", desktop);
            key.SetValue("ShellCmd", string.Empty);
            key.SetValue("AutoSaveFilename", "$fileName");
            key.SetValue("AutoSaveUseFileCmd", 0, RegistryValueKind.DWord);
        }
    }
}
