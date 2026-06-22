using System.Security;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class PdfCreatorVirtualPrinter : VirtualPrinterBase
{
    private const string RegPath = @"SOFTWARE\pdfforge\PDFCreator\Settings\ConversionProfiles\0";

    public override string PrinterName => "PDFCreator";

    public override void Initialize(string outputDirectory)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RegPath, RegistryKeyPermissionCheck.ReadWriteSubTree);
            if (key is null)
            {
                throw new InvalidOperationException($"Registry path not accessible: {RegPath}");
            }
            key.SetValue("TargetDirectory", outputDirectory);
            key.SetValue("FileNameTemplate", "<InputFilename>");
            key.SetValue("ShowOnlyErrorNotifications", "True");
            key.SetValue("ShowAllNotifications", "False");
            key.SetValue("ShowQuickActions", "False");
            key.SetValue("SkipPrintDialog", "True");
            key.SetValue("ShowProgress", "False");

            using RegistryKey autoSave = Registry.CurrentUser.CreateSubKey(RegPath + @"\AutoSave", RegistryKeyPermissionCheck.ReadWriteSubTree);
            autoSave.SetValue("Enabled", "True");
            autoSave.SetValue("ExistingFileBehaviour", "Overwrite");

            using RegistryKey openViewer = Registry.CurrentUser.CreateSubKey(RegPath + @"\OpenViewer", RegistryKeyPermissionCheck.ReadWriteSubTree);
            openViewer.SetValue("Enabled", "False");
            openViewer.SetValue("OpenWithPdfArchitect", "False");
        }
        catch (SecurityException ex)
        {
            throw new SecurityException($"No permissions to access registry at {RegPath}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Access denied to registry path {RegPath}", ex);
        }
    }

    public override void Restore()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RegPath, RegistryKeyPermissionCheck.ReadWriteSubTree);
            if (key is null)
            {
                return;
            }
            key.SetValue("TargetDirectory", "<Desktop>");
            key.SetValue("FileNameTemplate", "<Title>");
            key.SetValue("ShowOnlyErrorNotifications", "False");
            key.SetValue("ShowAllNotifications", "True");
            key.SetValue("ShowQuickActions", "True");
            key.SetValue("SkipPrintDialog", "False");
            key.SetValue("ShowProgress", "True");

            using RegistryKey autoSave = Registry.CurrentUser.CreateSubKey(RegPath + @"\AutoSave", RegistryKeyPermissionCheck.ReadWriteSubTree);
            autoSave.SetValue("Enabled", "False");

            using RegistryKey openViewer = Registry.CurrentUser.CreateSubKey(RegPath + @"\OpenViewer", RegistryKeyPermissionCheck.ReadWriteSubTree);
            openViewer.SetValue("Enabled", "True");
        }
        catch (SecurityException)
        {
            // Игнорируем ошибки при восстановлении — это не должно прерывать экспорт
        }
        catch (UnauthorizedAccessException)
        {
            // Игнорируем ошибки при восстановлении — это не должно прерывать экспорт
        }
    }
}
