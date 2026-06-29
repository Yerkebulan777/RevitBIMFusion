using CommonUtils.Logging;
using ExportModule.Infrastructure.Printers;
using Microsoft.Extensions.Logging;

namespace ExportModule.Infrastructure;

/// <summary>Межпроцессная очередь виртуальных принтеров с именованными Mutex.</summary>
internal sealed class VirtualPrinterQueue : IDisposable
{
    private static readonly TimeSpan _printerAcquireTimeout = TimeSpan.FromMinutes(5);
    private readonly (VirtualPrinterBase Printer, Mutex Mutex)[] _slots;
    private static readonly VirtualPrinterBase[] _allPrinters =
    [
        new Pdf24VirtualPrinter(),
        new PdfCreatorVirtualPrinter(),
    ];
    private static readonly ILogger _logger = AppLoggerFactory.CreateLogger("VirtualPrinterQueue");
    private readonly int _acquiredIndex;
    private bool _disposed;

    public static bool AnyPrinterInstalled() => _allPrinters.Any(p => p.IsInstalled());

    public VirtualPrinterBase Printer => _slots[_acquiredIndex].Printer;

    private VirtualPrinterQueue((VirtualPrinterBase Printer, Mutex Mutex)[] slots, int acquiredIndex)
    {
        _slots = slots;
        _acquiredIndex = acquiredIndex;
    }

    /// <summary>Ожидает любой свободный принтер из установленных. Возвращает null при таймауте.</summary>
    public static VirtualPrinterQueue? TryAcquire(TimeSpan? timeout = null)
    {
        string[] installed = _allPrinters.Where(p => p.IsInstalled()).Select(p => p.VirtualPrinterName).ToArray();

        if (installed.Length == 0)
        {
            _logger.LogError("No supported virtual PDF printer installed (checked: {Checked})",
                string.Join(", ", _allPrinters.Select(p => p.VirtualPrinterName)));
            return null;
        }

        _logger.LogInformation("Installed virtual printers: {Printers}", string.Join(", ", installed));

        (VirtualPrinterBase Printer, Mutex Mutex)[] slots =
        [
            .. _allPrinters.Where(p => p.IsInstalled()).Select(p => (p, new Mutex(false, $@"Global\VirtualPrinter{p.VirtualPrinterName}")))
        ];

        Mutex[] handles = [.. slots.Select(s => s.Mutex)];

        int idx;
        try
        {
            idx = WaitHandle.WaitAny(handles, timeout ?? _printerAcquireTimeout);
        }
        catch (AbandonedMutexException ex)
        {
            idx = ex.MutexIndex;
        }

        if (idx == WaitHandle.WaitTimeout)
        {
            foreach (Mutex m in handles)
            {
                m.Dispose();
            }

            _logger.LogError("Virtual printer acquire timed out after {Timeout}s (all installed printers busy)",
                (int)(timeout ?? _printerAcquireTimeout).TotalSeconds);
            return null;
        }

        _logger.LogInformation("Acquired virtual printer: {Printer}", slots[idx].Printer.VirtualPrinterName);

        return new VirtualPrinterQueue(slots, idx);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _slots[_acquiredIndex].Mutex.ReleaseMutex();
        }
        finally
        {
            foreach ((_, Mutex mutex) in _slots)
            {
                mutex.Dispose();
            }
        }
    }
}
