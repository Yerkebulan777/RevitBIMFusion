using System.Security;
using Microsoft.Win32;

namespace ExportModule.Infrastructure.Printers;

internal sealed class Pdf24VirtualPrinter : VirtualPrinterBase
{
    private const string RegPath = @"SOFTWARE\PDF24\Services\PDF";

    public override string PrinterName => "PDF24";

    public override void Initialize(string outputDirectory)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RegPath, RegistryKeyPermissionCheck.ReadWriteSubTree);
            if (key is null)
            {
                throw new InvalidOperationException($"Registry path not accessible: {RegPath}");
            }
            key.SetValue("Handler", "autoSave");
            key.SetValue("AutoSaveDir", outputDirectory);
            key.SetValue("AutoSaveShowProgress", 0, RegistryValueKind.DWord);
            key.SetValue("AutoSaveOverwriteFile", 1, RegistryValueKind.DWord);
            key.SetValue("AutoSaveUseFileChooser", 0, RegistryValueKind.DWord);
            key.SetValue("AutoSaveOpenDir", 0, RegistryValueKind.DWord);
            key.SetValue("AutoSaveFilename", "$fileName");
            key.SetValue("AutoSaveProfile", "default/medium");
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
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            key.SetValue("AutoSaveDir", desktop);
            key.SetValue("AutoSaveUseFileCmd", 0, RegistryValueKind.DWord);
            key.SetValue("ShellCmd", string.Empty);
            key.SetValue("AutoSaveFilename", "$fileName");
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
