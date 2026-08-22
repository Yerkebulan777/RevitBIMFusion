using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Infrastructure.Printers;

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
        _logger.LogInformation("Configured {Printer} for headless export: outputDir={Dir}", VirtualPrinterName, outputDirectory);
    }


    public override void ResetToDefaults()
    {
        using RegistryKey key = OpenKeyOrThrow(RegPath);
        using RegistryKey autoSave = OpenKeyOrThrow(RegPath + @"\AutoSave");
        using RegistryKey openViewer = OpenKeyOrThrow(RegPath + @"\OpenViewer");

        key.SetValue("ShowProgress", "True");
        key.SetValue("ShowQuickActions", "True");
        key.SetValue("SkipPrintDialog", "False");
        key.SetValue("FileNameTemplate", "<Title>");
        key.SetValue("TargetDirectory", "<Desktop>");
        key.SetValue("ShowAllNotifications", "True");
        key.SetValue("ShowOnlyErrorNotifications", "False");

        autoSave.SetValue("Enabled", "False");
        openViewer.SetValue("Enabled", "True");
    }



}
