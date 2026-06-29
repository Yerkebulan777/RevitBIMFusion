using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.ComponentModel;
using System.Security;

using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure.Printers;

internal abstract class VirtualPrinterBase
{
    /// <summary>
    /// Общий логгер для обоих виртуальных принтеров — настройка драйвера пишется в один раздел лога.
    /// </summary>
    protected static readonly ILogger _logger = LoggerFactory.CreateLogger<VirtualPrinterBase>();

    public abstract string VirtualPrinterName { get; }

    public bool IsInstalled()
    {
        if (string.IsNullOrWhiteSpace(VirtualPrinterName))
        {
            return false;
        }

        try
        {
            return new SysPrinterSettings { PrinterName = VirtualPrinterName }.IsValid;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Настраивает реестр принтера для headless-экспорта.
    /// </summary>
    public abstract void Initialize(string outputDirectory);

    /// <summary>
    /// Восстанавливает настройки реестра по умолчанию.
    /// </summary>
    public abstract void ResetToDefaults();

    /// <summary>
    /// Открывает (создаёт) ключ реестра для настройки принтера.
    /// </summary>
    protected static RegistryKey OpenKeyOrThrow(string path)
    {
        try
        {
            return Registry.CurrentUser.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree) ?? throw new InvalidOperationException($"Registry path not accessible: {path}");
        }
        catch (SecurityException ex)
        {
            throw new SecurityException($"No permissions to access registry at {path}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Access denied to registry path {path}", ex);
        }
    }

    /// <summary>
    /// Открывает ключ реестра для восстановления настроек.
    /// Молча возвращает null при отказе доступа — это не должно прерывать экспорт.
    /// </summary>
    protected static RegistryKey? TryOpenKeyForRestore(string path)
    {
        try
        {
            return Registry.CurrentUser.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
