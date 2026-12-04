using DrawingExportModule.Infrastructure.Printers;
using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Globalization;

using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace DrawingExportModule.Infrastructure;

internal sealed class VirtualPrinterQueue : IDisposable
{
    private static readonly TimeSpan PrinterAcquireTimeout = TimeSpan.FromMinutes(5);
    private readonly (Pdf24VirtualPrinter Printer, Mutex Mutex)[] _slots;
    private readonly int _acquiredIndex;
    private bool _disposed;

    public Pdf24VirtualPrinter Printer => _slots[_acquiredIndex].Printer;

    private VirtualPrinterQueue((Pdf24VirtualPrinter Printer, Mutex Mutex)[] slots, int acquiredIndex)
    {
        _slots = slots;
        _acquiredIndex = acquiredIndex;
    }

    private static Pdf24VirtualPrinter[] GetInstalledPrinters(ILogger logger, bool standardOnly)
    {
        try
        {
            return
            [
                .. SysPrinterSettings.InstalledPrinters.Cast<string>()
                    .Select(name => (Name: name, Number: GetPdf24PrinterNumber(name)))
                    .Where(x => x.Number == 0 || (!standardOnly && x.Number > 0)).OrderBy(x => x.Number)
                    .Select(x => x.Number == 0 ? Pdf24VirtualPrinter.Standard() : Pdf24VirtualPrinter.Numbered(x.Name)),
            ];
        }
        catch (Win32Exception ex)
        {
            logger.LogError(ex, "Printer list failed");
            return [];
        }
    }

    private static int GetPdf24PrinterNumber(string name)
    {
        if (string.Equals(name, "PDF24", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        const string prefix = "PDF24-";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            && number > 0 ? number : -1;
    }

    public static VirtualPrinterQueue? TryAcquire(ILogger logger, bool standardOnly, out string failureReason)
    {
        Pdf24VirtualPrinter[] installed = GetInstalledPrinters(logger, standardOnly);

        if (installed.Length == 0)
        {
            failureReason = standardOnly ? "Standard PDF24 printer not installed" : "No PDF printer installed";
            logger.LogError("{Reason}", failureReason);
            return null;
        }

        logger.LogInformation("PDF printers: {Printers}", string.Join(", ", installed.Select(p => p.VirtualPrinterName)));

        int startIndex = new Random().Next(installed.Length);

        (Pdf24VirtualPrinter Printer, Mutex Mutex)[] slots =
        [
            .. Enumerable.Range(0, installed.Length)
                .Select(i => installed[(startIndex + i) % installed.Length])
                .Select(p => (p, new Mutex(false, $@"Global\VirtualPrinter{p.VirtualPrinterName}")))
        ];

        Mutex[] handles = [.. slots.Select(s => s.Mutex)];

        int idx;
        try
        {
            idx = WaitHandle.WaitAny([.. handles], PrinterAcquireTimeout);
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

            failureReason = $"PDF printers busy after {(int)PrinterAcquireTimeout.TotalMinutes} min";
            logger.LogError("{Reason}", failureReason);
            return null;
        }


        logger.LogInformation("PDF printer: {Printer}", slots[idx].Printer.VirtualPrinterName);

        failureReason = string.Empty;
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
