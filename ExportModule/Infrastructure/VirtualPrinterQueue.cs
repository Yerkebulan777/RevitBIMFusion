using ExportModule.Infrastructure.Printers;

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

            return null;
        }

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
