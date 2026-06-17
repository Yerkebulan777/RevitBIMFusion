using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>
/// Поиск и создание форматов бумаги на уровне драйвера принтера (WinSpool).
/// Размеры хранятся в микрометрах (long), а сравнение с допуском выполняется в миллиметрах.
/// </summary>
public sealed class CustomPaperSizeManager(ILogger<CustomPaperSizeManager> logger)
{
    public const int Tolerance = 5000;
    private const int MutexTimeoutSec = 30;
    private const int PostCloseDelayMs = 1000;
    private const double CentiInchToUm = 25.4 * 1000 / 100.0;

    private const string GlobalMutexName = "Global\\{{{AddPrinterFormat}}}";

    private static readonly ConcurrentDictionary<string, SysPrinterSettings> _settingsCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Printer, long MinUm, long MaxUm), SysPaperSize?> _lookupCache = new();

    public static bool IsPrinterInstalled(string printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            try
            {
                return GetSettings(printerName).IsValid;
            }
            catch
            {
                return true;
            }
        }

        return false;
    }

    public bool GetOrCreatePaperSize(string printerName, double widthMm, double heightMm, out SysPaperSize? paperSize)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            paperSize = null;
            return false;
        }

        (long minUm, long maxUm) = ToMicrometers(widthMm, heightMm);
        (string printerName, long minUm, long maxUm) key = (printerName, minUm, maxUm);

        if (_lookupCache.TryGetValue(key, out SysPaperSize? cached))
        {
            paperSize = cached;
            return cached is not null;
        }

        string formatName = $"Custom {minUm / 1000:F0} x {maxUm / 1000:F0}";

        paperSize = FindPaper(printerName, formatName, minUm, maxUm);

        if (paperSize is null && CreatePaperFormat(printerName, formatName, minUm, maxUm))
        {
            paperSize = FindPaper(printerName, formatName, minUm, maxUm);

            if (paperSize is not null)
            {
                logger.LogInformation("Added custom paper format: {FormatName}", formatName);
            }
        }

        _lookupCache[key] = paperSize;

        if (paperSize is null)
        {
            logger.LogWarning("Could not obtain paper size {MinUm}x{MaxUm}um on {Printer}", minUm, maxUm, printerName);
        }

        return paperSize is not null;
    }

    /// <summary>
    /// Поиск PaperSize по приоритету: точное имя → точный размер (мкм) → размер с допуском.
    /// </summary>
    public static SysPaperSize? FindPaper(string printerName, string formatName, long minUm, long maxUm)
    {
        SysPrinterSettings ps = GetSettings(printerName);

        if (ps.IsValid)
        {
            SysPaperSize? toleranceMatch = null;

            foreach (SysPaperSize size in ps.PaperSizes)
            {
                if (!string.Equals(size.PaperName, formatName, StringComparison.OrdinalIgnoreCase))
                {
                    (long curMin, long curMax) = PaperSizeToMicrometers(size);

                    if (Math.Abs(curMin - minUm) < Tolerance && Math.Abs(curMax - maxUm) < Tolerance)
                    {
                        toleranceMatch = size;
                    }
                }

                toleranceMatch = size;
            }

            return toleranceMatch;
        }

        return null;
    }

    private static SysPrinterSettings GetSettings(string name) => _settingsCache.GetOrAdd(name, n => new SysPrinterSettings { PrinterName = n });

    private static (long MinUm, long MaxUm) ToMicrometers(double wMm, double hMm)
    {
        long w = (long)Math.Round(wMm * 1000, MidpointRounding.AwayFromZero);
        long h = (long)Math.Round(hMm * 1000, MidpointRounding.AwayFromZero);

        return (Math.Min(w, h), Math.Max(w, h));
    }

    private static (long MinUm, long MaxUm) PaperSizeToMicrometers(SysPaperSize s)
    {
        long w = (long)Math.Round(s.Width * CentiInchToUm, MidpointRounding.AwayFromZero);
        long h = (long)Math.Round(s.Height * CentiInchToUm, MidpointRounding.AwayFromZero);

        return (Math.Min(w, h), Math.Max(w, h));
    }

    private bool CreatePaperFormat(string printerName, string formatName, long minUm, long maxUm)
    {
        using var mutex = new Mutex(false, GlobalMutexName);

        if (mutex.WaitOne(TimeSpan.FromSeconds(MutexTimeoutSec)))
        {
            try
            {
                return TryAddForm(printerName, formatName, minUm, maxUm);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "CreatePaperFormat failed: {Message}", ex.Message);
                return false;
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }

        logger.LogWarning("Mutex timeout for {Format}", formatName);
        return false;
    }

    private bool TryAddForm(string printerName, string formatName, long minUm, long maxUm)
    {
        if (!TryOpenPrinter(printerName, out IntPtr h))
        {
            return false;
        }

        try
        {
            _ = PrinterApiWrapper.DeleteForm(h, formatName);
            PrinterApiWrapper.FormInfo1 info = BuildFormInfo(formatName, minUm, maxUm);
            if (PrinterApiWrapper.AddForm(h, 1, ref info))
            {
                return true;
            }

            logger.LogWarning("AddForm failed for {Format}, Win32 error: {Error}", formatName, PrinterApiWrapper.GetLastError());
            return false;
        }
        finally
        {
            TryClosePrinter(h);
        }
    }

    private bool TryOpenPrinter(string printerName, out IntPtr hPrinter)
    {
        var defaults = new PrinterApiWrapper.PrinterDefaults
        {
            DesiredAccess = PrinterApiWrapper.PrinterAccessAdminister | PrinterApiWrapper.PrinterAccessUse,
        };

        if (PrinterApiWrapper.OpenPrinter(printerName, out hPrinter, ref defaults))
        {
            return true;
        }

        logger.LogWarning("OpenPrinter failed for {Printer}", printerName);
        hPrinter = IntPtr.Zero;
        return false;
    }

    private static void TryClosePrinter(IntPtr h)
    {
        if (h != IntPtr.Zero && PrinterApiWrapper.ClosePrinter(h))
        {
            Thread.Sleep(PostCloseDelayMs);
        }
    }

    private static PrinterApiWrapper.FormInfo1 BuildFormInfo(string formatName, long minUm, long maxUm)
    {
        int w = (int)Math.Min(minUm, int.MaxValue);
        int h = (int)Math.Min(maxUm, int.MaxValue);
        return new()
        {
            pName = formatName,
            Size = { Width = w, Height = h },
            ImageableArea = { Left = 0, Top = 0, Right = w, Bottom = h },
        };
    }


}
