using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>Поиск/создание форматов бумаги в WinSpool для группы листов (см. <see cref="SheetFormatGrouper"/> для группировки).</summary>
public sealed class PaperSizeManager(ILogger<PaperSizeManager> logger)
{
    private readonly ConcurrentDictionary<(string PrinterName, double MinUm, double MaxUm), SysPaperSize> _lookupCache = new();

    private const string GlobalMutexName = @"Global\AddPrinterFormat";
    private const int SheetSizeToleranceMm = 5;
    private const int TimeoutMs = 100;

    public bool GetOrCreatePaperSize(string printerName, SheetFormatGroup group, out SysPaperSize? paperSize)
    {
        (double minUm, double maxUm) = ToMicrometers(group.MinSideMm, group.MaxSideMm);

        paperSize = GetCachedOrFind(printerName, minUm, maxUm);

        bool foundExisting = paperSize is not null;

        if (paperSize is null && CreatePaperFormat(printerName, minUm, maxUm))
        {
            paperSize = GetCachedOrFind(printerName, minUm, maxUm);
        }

        if (paperSize is not null)
        {
            (double matchedMinUm, double matchedMaxUm) = PaperSizeToMicrometers(paperSize);
            double minDiffMm = Math.Abs(matchedMinUm - minUm) / 1000;
            double maxDiffMm = Math.Abs(matchedMaxUm - maxUm) / 1000;

            logger.LogDebug("Paper size for {Format} ({Orientation}): {Source} '{Name}' {MatchedMinMm:F1}x{MatchedMaxMm:F1}mm on {Printer}, requested {ReqMinMm:F0}x{ReqMaxMm:F0}mm, diff {MinDiffMm:F1}/{MaxDiffMm:F1}mm",
                group.FormatName, group.Orientation,
                foundExisting ? "found" : "created",
                paperSize.PaperName, matchedMinUm / 1000, matchedMaxUm / 1000, printerName,
                group.MinSideMm, group.MaxSideMm, minDiffMm, maxDiffMm);
        }
        else
        {
            logger.LogWarning("No paper size available for {Format} ({Orientation}) on {Printer}", group.FormatName, group.Orientation, printerName);
        }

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

        SysPaperSize? matchedPaper = null;
        SysPaperSize? nearestMiss = null;
        double nearestMissDiffUm = double.MaxValue;

        if (settings.IsValid)
        {
            double thresholdUm = SheetSizeToleranceMm * 1000;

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

                if (minDiff < thresholdUm && maxDiff < thresholdUm)
                {
                    thresholdUm = diffUm;

                    matchedPaper = size;

                    if (thresholdUm < 1000)
                    {
                        break;
                    }
                }
            }
        }

        if (matchedPaper is null && nearestMiss is not null)
        {
            logger.LogDebug("No paper size within {ToleranceMm}mm tolerance for {MinMm:F0}x{MaxMm:F0}mm on {Printer}; nearest is '{Name}' {NearestMinMm:F1}x{NearestMaxMm:F1}mm (off by {DiffMm:F1}mm)",
                SheetSizeToleranceMm, minUm / 1000, maxUm / 1000, printerName,
                nearestMiss.PaperName, PaperSizeToMicrometers(nearestMiss).MinUm / 1000, PaperSizeToMicrometers(nearestMiss).MaxUm / 1000, nearestMissDiffUm / 1000);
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
            finally
            {
                mutex.ReleaseMutex();
            }
        }

        logger.LogWarning("Mutex timeout for {Format}; another process holds the form-creation lock", formatName);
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
                    // Race: формат добавлен другим процессом после нашего FindPaper — found/created логируется в GetOrCreatePaperSize.
                    return true;
                }

                if (!PrinterApiWrapper.DeleteForm(hPrinter, formatName))
                {
                    int deleteErr = Marshal.GetLastWin32Error();
                    logger.LogDebug("DeleteForm skipped for {Format}, Win32 error: {Error} (expected if absent)", formatName, deleteErr);
                }

                PrinterApiWrapper.FormInfo1 info = BuildFormInfo(formatName, minUm, maxUm);

                if (PrinterApiWrapper.AddForm(hPrinter, 1, ref info))
                {
                    return true;
                }

                int lastErr = Marshal.GetLastWin32Error();

                throw new InvalidOperationException(
                    $"PaperSizeManager: AddForm failed for format '{formatName}' on printer '{printerName}'. "
                    + $"Win32 error: {lastErr}. This is a printer-driver / spooler configuration issue — "
                    + $"check that the current user has permission to add printer forms.");
            }
            finally
            {
                _ = TryClosePrinter(hPrinter);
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

    private static bool TryClosePrinter(IntPtr h) => h != IntPtr.Zero && PrinterApiWrapper.ClosePrinter(h);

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
