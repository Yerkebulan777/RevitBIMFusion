using CommonUtils.Logging;
using ExportModule.Infrastructure.Printers;
using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>Межпроцессная очередь виртуальных принтеров с именованными Mutex.</summary>
internal sealed class VirtualPrinterQueue : IDisposable
{
    private static readonly TimeSpan _printerAcquireTimeout = TimeSpan.FromMinutes(30);
    private readonly (VirtualPrinterBase Printer, Mutex Mutex)[] _slots;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<VirtualPrinterQueue>();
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
            _logger.LogError(ex, "Failed to read installed Windows printers");
            return [];
        }
    }

    internal static VirtualPrinterBase[] CreateSupportedPrinters(IEnumerable<string> installedPrinterNames)
    {
        var names = new HashSet<string>(installedPrinterNames, StringComparer.OrdinalIgnoreCase);
        List<VirtualPrinterBase> printers =
        [
            .. names
                .Select(name => (Name: name, Number: GetPdf24PrinterNumber(name)))
                .Where(x => x.Number >= 0)
                .OrderBy(x => x.Number)
                .Select(x => new Pdf24VirtualPrinter(x.Name)),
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
            && int.TryParse(name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            && number > 0
                ? number
                : -1;
    }

    /// <summary>
    /// Ожидает любой свободный принтер из установленных. Возвращает null и причину отказа в
    /// <paramref name="failureReason"/> при отсутствии принтеров или таймауте захвата.
    /// </summary>
    public static VirtualPrinterQueue? TryAcquire(out string failureReason, TimeSpan? timeout = null)
    {
        VirtualPrinterBase[] installed = GetInstalledPrinters();

        if (installed.Length == 0)
        {
            failureReason = "No supported virtual PDF printer installed (PDF24, PDF24-N, PDFCreator)";
            _logger.LogError("{Reason}", failureReason);
            return null;
        }

        _logger.LogInformation("Installed virtual printers: {Printers}",
            string.Join(", ", installed.Select(p => p.VirtualPrinterName)));

        (VirtualPrinterBase Printer, Mutex Mutex)[] slots =
        [
            .. installed.Select(p => (p, new Mutex(false, $@"Global\VirtualPrinter{p.VirtualPrinterName}")))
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
            failureReason = $"All {installed.Length} virtual printer(s) busy after {(int)effective.TotalMinutes} min";
            _logger.LogError("{Reason}", failureReason);
            return null;
        }

        using var process = Process.GetCurrentProcess();
        _logger.LogInformation("Selected virtual PDF printer: {Printer}; Revit PID={ProcessId}",
            slots[idx].Printer.VirtualPrinterName, process.Id);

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
