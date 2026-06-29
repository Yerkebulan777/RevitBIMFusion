using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter : VirtualPrinterBase
{
    private const string RegPath = @"SOFTWARE\PDF24\Services\PDF";
    public override string VirtualPrinterName => "PDF24";

    public override void Initialize(string outputDirectory)
    {
        using RegistryKey key = OpenKeyOrThrow(RegPath);

        key.SetValue("Handler", "autoSave");
        key.SetValue("AutoSaveDir", outputDirectory);
        key.SetValue("AutoSaveShowProgress", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOverwriteFile", 1, RegistryValueKind.DWord);
        key.SetValue("AutoSaveUseFileChooser", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveOpenDir", 0, RegistryValueKind.DWord);
        key.SetValue("AutoSaveProfile", "default/medium");
        key.SetValue("AutoSaveFilename", "$fileName");

        // Доказательство настройки драйвера: ключевые значения headless-экспорта применены.
        _logger.LogInformation(
            "Configured {Printer} for headless export: outputDir={Dir}, autosave=on, profile={Profile}, filenameTemplate={Tpl}, dialogs=off, overwrite=on",
            VirtualPrinterName, outputDirectory, "default/medium", "$fileName");
    }

    public override void ResetToDefaults()
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        using RegistryKey? key = TryOpenKeyForRestore(RegPath);

        if (key is not null)
        {
            key.SetValue("AutoSaveDir", desktop);
            key.SetValue("ShellCmd", string.Empty);
            key.SetValue("AutoSaveFilename", "$fileName");
            key.SetValue("AutoSaveUseFileCmd", 0, RegistryValueKind.DWord);
        }
    }
}
