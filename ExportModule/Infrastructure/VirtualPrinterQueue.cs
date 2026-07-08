using CommonUtils.Logging;
using ExportModule.Infrastructure.Printers;
using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Globalization;

using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>Очередь PDF-принтеров.</summary>
internal sealed class VirtualPrinterQueue : IDisposable
{
    private static readonly TimeSpan _printerAcquireTimeout = TimeSpan.FromMinutes(5);
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<VirtualPrinterQueue>();
    private readonly (VirtualPrinterBase Printer, Mutex Mutex)[] _slots;
    private readonly int _acquiredIndex;
    private bool _disposed;

    public static bool AnyPrinterInstalled() => GetInstalledPrinters().Length > 0;

    public VirtualPrinterBase Printer => _slots[_acquiredIndex].Printer;

    private VirtualPrinterQueue((VirtualPrinterBase Printer, Mutex Mutex)[] slots, int acquiredIndex)
    {
        _slots = slots;
        _acquiredIndex = acquiredIndex;
    }

    private static VirtualPrinterBase[] GetInstalledPrinters()
    {
        try
        {
            return CreateSupportedPrinters(SysPrinterSettings.InstalledPrinters.Cast<string>());
        }
        catch (Win32Exception ex)
        {
            _logger.LogError(ex, "Printer list failed");
            return [];
        }
    }

    internal static VirtualPrinterBase[] CreateSupportedPrinters(IEnumerable<string> installedPrinterNames)
    {
        var names = new HashSet<string>(installedPrinterNames, StringComparer.OrdinalIgnoreCase);

        List<VirtualPrinterBase> printers =
        [
            .. names.Select(name => (Name: name, Number: GetPdf24PrinterNumber(name))).Where(x => x.Number >= 0).OrderBy(x => x.Number)
                .Select(x => x.Number == 0 ? Pdf24VirtualPrinter.Standard() : Pdf24VirtualPrinter.Numbered(x.Name)),
        ];

        if (names.Contains("PDFCreator"))
        {
            printers.Add(new PdfCreatorVirtualPrinter());
        }

        return [.. printers];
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

    /// <summary>Занимает свободный PDF-принтер.</summary>
    public static VirtualPrinterQueue? TryAcquire(out string failureReason, TimeSpan? timeout = null)
    {
        VirtualPrinterBase[] installed = GetInstalledPrinters();

        if (installed.Length == 0)
        {
            failureReason = "No PDF printer installed";
            _logger.LogError("{Reason}", failureReason);
            return null;
        }

        _logger.LogInformation("PDF printers: {Printers}", string.Join(", ", installed.Select(p => p.VirtualPrinterName)));

        // Иначе WaitAny всегда выбирает первый.
        int startIndex = new Random().Next(installed.Length);
        int rotatedCount = installed.Length;

        (VirtualPrinterBase Printer, Mutex Mutex)[] slots =
        [
            .. Enumerable.Range(0, rotatedCount)
                .Select(i => installed[(startIndex + i) % rotatedCount])
                .Select(p => (p, new Mutex(false, $@"Global\VirtualPrinter{p.VirtualPrinterName}")))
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

            TimeSpan effective = timeout ?? _printerAcquireTimeout;
            failureReason = $"PDF printers busy after {(int)effective.TotalMinutes} min";
            _logger.LogError("{Reason}", failureReason);
            return null;
        }


        _logger.LogInformation("PDF printer: {Printer}", slots[idx].Printer.VirtualPrinterName);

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
