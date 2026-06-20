using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class PdfCreatorVirtualPrinter : VirtualPrinterBase
{
    private const string RegPath = @"SOFTWARE\pdfforge\PDFCreator\Settings\ConversionProfiles\0";

    public override string PrinterName => "PDFCreator";

    public override void Initialize(string outputDirectory)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegPath);
        key.SetValue("TargetDirectory", outputDirectory);
        key.SetValue("FileNameTemplate", "<InputFilename>");
        key.SetValue("ShowOnlyErrorNotifications", "True");
        key.SetValue("ShowAllNotifications", "False");
        key.SetValue("ShowQuickActions", "False");
        key.SetValue("SkipPrintDialog", "True");
        key.SetValue("ShowProgress", "False");

        using RegistryKey autoSave = Registry.CurrentUser.CreateSubKey(RegPath + @"\AutoSave");
        autoSave.SetValue("Enabled", "True");
        autoSave.SetValue("ExistingFileBehaviour", "Overwrite");

        using RegistryKey openViewer = Registry.CurrentUser.CreateSubKey(RegPath + @"\OpenViewer");
        openViewer.SetValue("Enabled", "False");
        openViewer.SetValue("OpenWithPdfArchitect", "False");
    }

    public override void Restore()
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RegPath);
        key.SetValue("TargetDirectory", "<Desktop>");
        key.SetValue("FileNameTemplate", "<Title>");
        key.SetValue("ShowOnlyErrorNotifications", "False");
        key.SetValue("ShowAllNotifications", "True");
        key.SetValue("ShowQuickActions", "True");
        key.SetValue("SkipPrintDialog", "False");
        key.SetValue("ShowProgress", "True");

        using RegistryKey autoSave = Registry.CurrentUser.CreateSubKey(RegPath + @"\AutoSave");
        autoSave.SetValue("Enabled", "False");

        using RegistryKey openViewer = Registry.CurrentUser.CreateSubKey(RegPath + @"\OpenViewer");
        openViewer.SetValue("Enabled", "True");
    }
}
