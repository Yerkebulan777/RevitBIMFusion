using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>Форматы бумаги WinSpool.</summary>
public sealed class PaperSizeManager(ILogger<PaperSizeManager> logger)
{
    private readonly Dictionary<(string PrinterName, double MinUm, double MaxUm), SysPaperSize> _lookupCache = [];

    private const string GlobalMutexName = @"Global\AddPrinterFormat";

    private const int TimeoutMs = 100;


    public bool GetOrCreatePaperSize(string printerName, SheetFormatGroup group, out SysPaperSize? paperSize)
    {
        (double minUm, double maxUm) = ToMicrometers(group.Format.MinMm, group.Format.MaxMm);

        paperSize = GetCachedOrFind(printerName, minUm, maxUm);

        if (paperSize is null && CreatePaperFormat(printerName, group.Format.Name, minUm, maxUm))
        {
            paperSize = GetCachedOrFind(printerName, minUm, maxUm);
        }

        logger.LogDebug("Paper {Format}: System format {Name} ", group.Format.Name, paperSize?.PaperName ?? "Unknown");

        return paperSize is not null;
    }


    private SysPaperSize? GetCachedOrFind(string printerName, double minUm, double maxUm)
    {
        (string printerName, double minUm, double maxUm) key = (printerName, minUm, maxUm);

        if (_lookupCache.TryGetValue(key, out SysPaperSize? cached))
        {
            return cached;
        }

        SysPaperSize? found = FindPaper(printerName, minUm, maxUm);

        if (found is not null)
        {
            _lookupCache[key] = found;
        }

        return found;
    }

    /// <summary>Ищет PaperSize с минимальным допуском.</summary>
    private SysPaperSize? FindPaper(string printerName, double minUm, double maxUm)
    {
        var settings = new SysPrinterSettings { PrinterName = printerName };

        double bestDiffUm = SheetFormatGrouper.SheetSizeToleranceMm * 1000;

        double nearestMissDiffUm = double.MaxValue;

        SysPaperSize? matchedPaper = null;
        SysPaperSize? nearestMiss = null;

        if (settings.IsValid)
        {
            foreach (SysPaperSize size in settings.PaperSizes)
            {
                (double curMinUm, double curMaxUm) = PaperSizeToMicrometers(size);

                double minDiff = Math.Abs(curMinUm - minUm);
                double maxDiff = Math.Abs(curMaxUm - maxUm);

                double diffUm = Math.Max(minDiff, maxDiff);

                if (diffUm < nearestMissDiffUm)
                {
                    nearestMissDiffUm = diffUm;
                    nearestMiss = size;
                }

                if (minDiff < bestDiffUm && maxDiff < bestDiffUm)
                {
                    bestDiffUm = diffUm;

                    matchedPaper = size;

                    // Совпадение точнее 1 мм — дальше искать нечего.
                    if (bestDiffUm < 1000)
                    {
                        break;
                    }
                }
            }
        }

        if (matchedPaper is null && nearestMiss is not null)
        {
            logger.LogDebug("Nearest paper: {Name} {NearestMinMm:F1}x{NearestMaxMm:F1}, diff {DiffMm:F1}mm",
                nearestMiss.PaperName, PaperSizeToMicrometers(nearestMiss).MinUm / 1000, PaperSizeToMicrometers(nearestMiss).MaxUm / 1000, nearestMissDiffUm / 1000);
        }

        return matchedPaper;
    }

    private static (double MinUm, double MaxUm) PaperSizeToMicrometers(SysPaperSize size)
    {
        const double hundredthInchToUm = 254d;

        double widthUm = Math.Round(size.Width * hundredthInchToUm, MidpointRounding.AwayFromZero);
        double heightUm = Math.Round(size.Height * hundredthInchToUm, MidpointRounding.AwayFromZero);

        return NormalizeOrientation(widthUm, heightUm);
    }

    private static (double MinUm, double MaxUm) ToMicrometers(double wMm, double hMm)
    {
        double widthUm = Math.Round(wMm * 1000, MidpointRounding.AwayFromZero);
        double heightUm = Math.Round(hMm * 1000, MidpointRounding.AwayFromZero);

        return NormalizeOrientation(widthUm, heightUm);
    }

    /// <summary>Приводит размеры к каноническому виду (короткая, длинная сторона) — независимость от ориентации.</summary>
    private static (double MinUm, double MaxUm) NormalizeOrientation(double widthUm, double heightUm) => (Math.Min(widthUm, heightUm), Math.Max(widthUm, heightUm));

    private bool CreatePaperFormat(string printerName, string formatName, double minUm, double maxUm)
    {
        using var mutex = new Mutex(false, GlobalMutexName);

        if (mutex.WaitOne(TimeSpan.FromMilliseconds(TimeoutMs)))
        {
            try
            {
                return TryAddForm(printerName, formatName, minUm, maxUm);
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }

        logger.LogWarning("Form lock timeout: {Format}", formatName);
        return false;
    }

    private bool TryAddForm(string printerName, string formatName, double minUm, double maxUm)
    {
        if (TryOpenPrinter(printerName, out IntPtr hPrinter))
        {
            try
            {
                SysPaperSize? existingPaper = FindPaper(printerName, minUm, maxUm);

                if (existingPaper is not null)
                {
                    // Формат добавил другой процесс.
                    return true;
                }

                if (!PrinterApiWrapper.DeleteForm(hPrinter, formatName))
                {
                    int deleteErr = Marshal.GetLastWin32Error();
                    logger.LogDebug("DeleteForm skipped: {Format}, {Error}", formatName, deleteErr);
                }

                PrinterApiWrapper.FormInfo1 info = BuildFormInfo(formatName, minUm, maxUm);

                if (PrinterApiWrapper.AddForm(hPrinter, 1, ref info))
                {
                    return true;
                }

                int lastErr = Marshal.GetLastWin32Error();

                throw new InvalidOperationException(
                    $"AddForm failed for '{formatName}' on '{printerName}'. Win32 error: {lastErr}.");
            }
            finally
            {
                if (hPrinter != IntPtr.Zero)
                {
                    _ = PrinterApiWrapper.ClosePrinter(hPrinter);
                }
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

        logger.LogWarning("OpenPrinter failed: {Printer}", printerName);
        hPrinter = IntPtr.Zero;
        return false;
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
