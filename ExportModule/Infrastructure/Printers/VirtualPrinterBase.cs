using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Security;

namespace ExportModule.Infrastructure.Printers;

internal abstract class VirtualPrinterBase
{
    /// <summary>
    /// Общий логгер для обоих виртуальныхPrinters — настройка драйвера пишется в один раздел лога.
    /// </summary>
    protected static readonly ILogger _logger = LoggerFactory.CreateLogger<VirtualPrinterBase>();

    public abstract string VirtualPrinterName { get; }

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
            return Registry.CurrentUser.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree);
        }
        catch (SecurityException ex)
        {
            throw new SecurityException($"No permissions to access registry at {path}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException($"Access denied to registry path {path}", ex);
        }
        catch (Exception ex) when (ex is not (SecurityException or UnauthorizedAccessException))
        {
            throw new InvalidOperationException($"Registry path not accessible: {path}", ex);
        }
    }



}
