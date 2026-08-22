using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Infrastructure.Printers;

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
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Registry path not accessible: {path}", ex);
        }
    }



}
