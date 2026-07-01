using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter : VirtualPrinterBase
{
    private const string ServiceRoot = @"SOFTWARE\PDF24\Services\";

    public override string VirtualPrinterName { get; }
    internal string RegistryPath { get; }

    internal Pdf24VirtualPrinter(string virtualPrinterName)
    {
        VirtualPrinterName = virtualPrinterName;
        RegistryPath = ServiceRoot
            + (string.Equals(virtualPrinterName, "PDF24", StringComparison.OrdinalIgnoreCase)
                ? "PDF"
                : virtualPrinterName);
    }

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
