using ExportModule.Infrastructure.Printers;

namespace ExportModule.Infrastructure;

/// <summary>Межпроцессная очередь виртуальных принтеров с именованными Mutex.</summary>
internal sealed class VirtualPrinterQueue : IDisposable
{
    private static readonly VirtualPrinterBase[] _allPrinters =
    [
        new Pdf24VirtualPrinter(),
        new PdfCreatorVirtualPrinter(),
    ];

    /// <summary>Таймаут ожидания захвата виртуального принтера. Значение 5 минут выбрано как компромисс между ожиданием освобождения принтера и обратной связью для пользователя.</summary>
    private static readonly TimeSpan PrinterAcquireTimeout = TimeSpan.FromMinutes(5);

    private readonly VirtualPrinterBase[] _installed;
    private readonly Mutex[] _mutexes;
    private readonly int _acquiredIndex;
    private bool _disposed;

    public static IReadOnlyList<VirtualPrinterBase> All => _allPrinters;

    public VirtualPrinterBase Printer => _installed[_acquiredIndex];

    private VirtualPrinterQueue(VirtualPrinterBase[] installed, Mutex[] mutexes, int acquiredIndex)
    {
        _mutexes = mutexes;
        _installed = installed;
        _acquiredIndex = acquiredIndex;
    }

    /// <summary>Ожидает любой свободный принтер из установленных. Возвращает null при таймауте.</summary>
    public static VirtualPrinterQueue? TryAcquire(TimeSpan? timeout = null)
    {
        VirtualPrinterBase[] installed = [.. _allPrinters.Where(p => p.IsInstalled())];

        if (installed.Length != 0)
        {
            Mutex[] mutexes = [.. installed.Select(p => new Mutex(false, $@"Global\VirtualPrinter_{p.PrinterName}"))];

            int idx;

            try
            {
                idx = WaitHandle.WaitAny(mutexes, timeout ?? PrinterAcquireTimeout);
            }
            catch (AbandonedMutexException ex)
            {
                idx = ex.MutexIndex;
                // Освободить остальные mutex'ы для предотвращения deadlock в других процессах
                for (int i = 0; i < mutexes.Length; i++)
                {
                    if (i != idx)
                    {
                        mutexes[i].Dispose();
                    }
                }
            }

            if (idx == WaitHandle.WaitTimeout)
            {
                foreach (Mutex m in mutexes)
                {
                    m.Dispose();
                }

                return null;
            }

            return new VirtualPrinterQueue(installed, mutexes, idx);
        }

        return null;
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
            _mutexes[_acquiredIndex].ReleaseMutex();
        }
        finally
        {
            foreach (Mutex m in _mutexes)
            {
                m.Dispose();
            }
        }
    }
}
