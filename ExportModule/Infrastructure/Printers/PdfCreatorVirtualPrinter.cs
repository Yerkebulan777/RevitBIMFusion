using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class PdfCreatorVirtualPrinter : VirtualPrinterBase
{
    private const string RegPath = @"SOFTWARE\pdfforge\PDFCreator\Settings\ConversionProfiles\0";

    public override string VirtualPrinterName => "PDFCreator";

    public override void Initialize(string outputDirectory)
    {
        using RegistryKey key = OpenKeyOrThrow(RegPath);
        key.SetValue("TargetDirectory", outputDirectory);
        key.SetValue("FileNameTemplate", "<InputFilename>");
        key.SetValue("ShowOnlyErrorNotifications", "True");
        key.SetValue("ShowAllNotifications", "False");
        key.SetValue("ShowQuickActions", "False");
        key.SetValue("SkipPrintDialog", "True");
        key.SetValue("ShowProgress", "False");

        using RegistryKey autoSave = OpenKeyOrThrow(RegPath + @"\AutoSave");
        autoSave.SetValue("Enabled", "True");
        autoSave.SetValue("ExistingFileBehaviour", "Overwrite");

        using RegistryKey openViewer = OpenKeyOrThrow(RegPath + @"\OpenViewer");
        openViewer.SetValue("Enabled", "False");
        openViewer.SetValue("OpenWithPdfArchitect", "False");

        // Доказательство настройки драйвера: ключевые значения headless-экспорта применены.
        _logger.LogInformation(
            "Configured {Printer} for headless export: outputDir={Dir}, autosave=on, filenameTemplate={Tpl}, dialogs=off, openViewer=off, overwrite=on",
            VirtualPrinterName, outputDirectory, "<InputFilename>");
    }

    public override void ResetToDefaults()
    {
        using RegistryKey? key = TryOpenKeyForRestore(RegPath);

        if (key is not null)
        {
            key.SetValue("TargetDirectory", "<Desktop>");
            key.SetValue("FileNameTemplate", "<Title>");
            key.SetValue("ShowOnlyErrorNotifications", "False");
            key.SetValue("ShowAllNotifications", "True");
            key.SetValue("ShowQuickActions", "True");
            key.SetValue("SkipPrintDialog", "False");
            key.SetValue("ShowProgress", "True");

            using RegistryKey? autoSave = TryOpenKeyForRestore(RegPath + @"\AutoSave");
            autoSave?.SetValue("Enabled", "False");

            using RegistryKey? openViewer = TryOpenKeyForRestore(RegPath + @"\OpenViewer");
            openViewer?.SetValue("Enabled", "True");
        }
    }
}
