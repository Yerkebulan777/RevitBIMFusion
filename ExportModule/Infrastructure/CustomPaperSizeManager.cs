using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>
/// Поиск и создание форматов бумаги на уровне драйвера принтера (WinSpool).
/// Размеры хранятся в микрометрах (µm); сравнение в <see cref="FindPaper"/> идёт в тех же единицах.
/// <paramref name="toleranceMm"/> (мм) — допуск по каждой стороне при поиске существующего
/// формата в драйвере принтера. Значение пробрасывается из <c>PrinterPdfConfig.SheetSizeTolerance</c>
/// через DI (см. <c>ExportModuleModule.RegisterServices</c>).
/// </summary>
public sealed class CustomPaperSizeManager(ILogger<CustomPaperSizeManager> logger, int toleranceMm = 5)
{
    private readonly ConcurrentDictionary<(string PrinterName, double MinUm, double MaxUm), SysPaperSize> _lookupCache = new();

    private const string GlobalMutexName = "Global\\{{{AddPrinterFormat}}}";
    private readonly int _toleranceUm = toleranceMm * 1000;
    private const int TimeoutMs = 100;


    public static bool IsPrinterInstalled(string printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            try
            {
                return new SysPrinterSettings { PrinterName = printerName }.IsValid;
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
        (double minUm, double maxUm) = ToMicrometers(widthMm, heightMm);

        (string printerName, double minUm, double maxUm) key = (printerName, minUm, maxUm);

        if (!_lookupCache.TryGetValue(key, out paperSize))
        {
            paperSize = FindPaper(printerName, minUm, maxUm);

            if (paperSize is null && CreatePaperFormat(printerName, minUm, maxUm))
            {
                paperSize = FindPaper(printerName, minUm, maxUm);

                if (paperSize is not null)
                {
                    _lookupCache[key] = paperSize;
                }
            }
        }

        return paperSize is not null;
    }

    public bool TryFindPaperSize(string printerName, double widthMm, double heightMm, out SysPaperSize? paperSize)
    {
        (double minUm, double maxUm) = ToMicrometers(widthMm, heightMm);

        (string printerName, double minUm, double maxUm) key = (printerName, minUm, maxUm);

        if (_lookupCache.TryGetValue(key, out paperSize))
        {
            return true;
        }

        paperSize = FindPaper(printerName, minUm, maxUm);

        if (paperSize is not null)
        {
            _lookupCache[key] = paperSize;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Поиск PaperSize → размер с минимальным допуском.
    /// </summary>
    private SysPaperSize? FindPaper(string printerName, double minUm, double maxUm)
    {
        var settings = new SysPrinterSettings { PrinterName = printerName };

        SysPaperSize? matchedPaper = null;

        if (settings.IsValid)
        {
            double thresholdUm = _toleranceUm;

            foreach (SysPaperSize size in settings.PaperSizes)
            {
                (double curMinUm, double curMaxUm) = PaperSizeToMicrometers(size);

                double minDiff = Math.Abs(curMinUm - minUm);
                double maxDiff = Math.Abs(curMaxUm - maxUm);

                if (minDiff < thresholdUm && maxDiff < thresholdUm)
                {
                    thresholdUm = Math.Max(minDiff, maxDiff);

                    matchedPaper = size;

                    if (thresholdUm < 100)
                    {
                        break;
                    }
                }
            }
        }

        return matchedPaper;
    }

    private static (double MinUm, double MaxUm) PaperSizeToMicrometers(SysPaperSize size)
    {
        const double hundredthInchToUm = 254d;

        double widthUm = Math.Round(size.Width * hundredthInchToUm, MidpointRounding.AwayFromZero);
        double heightUm = Math.Round(size.Height * hundredthInchToUm, MidpointRounding.AwayFromZero);

        return (Math.Min(widthUm, heightUm), Math.Max(widthUm, heightUm));
    }

    private static (double MinUm, double MaxUm) ToMicrometers(double wMm, double hMm)
    {
        double widthUm = Math.Round(wMm * 1000, MidpointRounding.AwayFromZero);
        double heightUm = Math.Round(hMm * 1000, MidpointRounding.AwayFromZero);

        return (Math.Min(widthUm, heightUm), Math.Max(widthUm, heightUm));
    }

    private bool CreatePaperFormat(string printerName, double minUm, double maxUm)
    {
        string formatName = $"Custom {minUm / 1000:F0} x {maxUm / 1000:F0}";

        using var mutex = new Mutex(false, GlobalMutexName);

        if (mutex.WaitOne(TimeSpan.FromMilliseconds(TimeoutMs)))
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

    private bool TryAddForm(string printerName, string formatName, double minUm, double maxUm)
    {
        if (TryOpenPrinter(printerName, out IntPtr h))
        {
            try
            {
                if (!PrinterApiWrapper.DeleteForm(h, formatName))
                {
                    int deleteErr = PrinterApiWrapper.GetLastError();
                    logger.LogDebug(
                        "DeleteForm returned false for {Format}, Win32 error: {Error} (expected if format did not exist)",
                        formatName, deleteErr);
                }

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

        return false;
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
            Thread.Sleep(TimeoutMs);
        }
    }

    private static PrinterApiWrapper.FormInfo1 BuildFormInfo(string formatName, double minUm, double maxUm)
    {
        int width = (int)Math.Min(minUm, int.MaxValue);
        int height = (int)Math.Min(maxUm, int.MaxValue);

        return new()
        {
            pName = formatName,
            Size = { Width = width, Height = height },
            ImageableArea = { Left = 0, Top = 0, Right = width, Bottom = height },
        };
    }



}
