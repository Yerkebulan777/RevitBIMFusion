using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DrawingExportModule.Infrastructure.Printers;

internal abstract class VirtualPrinterBase
{
    protected static readonly ILogger _logger = LoggerFactory.CreateLogger<VirtualPrinterBase>();

    public abstract string VirtualPrinterName { get; }

    public abstract void Initialize(string outputDirectory);

    public abstract void ResetToDefaults();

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
