using DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Infrastructure;

/// <summary>Форматы бумаги WinSpool.</summary>
public sealed class PaperSizeManager(ILogger<PaperSizeManager> logger)
{
    private const string GlobalMutexName = @"Global\AddPrinterFormat";
    private const double HundredthInchToUm = 254d;
    private const int TimeoutMs = 100;

    public bool GetOrCreatePaperSize(string printerName, SheetFormatGroup group, out SysPaperSize? paperSize)
    {
        double widthUm = MillimetersToMicrometers(group.Format.MinMm);
        double heightUm = MillimetersToMicrometers(group.Format.MaxMm);

        double minUm = Math.Min(widthUm, heightUm);
        double maxUm = Math.Max(widthUm, heightUm);

        paperSize = FindPaper(printerName, minUm, maxUm);

        if (paperSize is null && CreatePaperFormat(printerName, group.Format.Name, minUm, maxUm))
        {
            paperSize = FindPaper(printerName, minUm, maxUm);
        }

        logger.LogDebug("Paper {Format}: System format found {PaperName} ", group.Format.Name, paperSize?.PaperName ?? "Unknown");

        return paperSize is not null;
    }

    /// <summary>
    /// Ищет PaperSize с минимальным допуском.
    /// </summary>
    private static SysPaperSize? FindPaper(string printerName, double minUm, double maxUm)
    {
        var settings = new SysPrinterSettings { PrinterName = printerName };

        double bestDiffUm = SheetFormatGrouper.SheetSizeToleranceMm * 1000;

        SysPaperSize? matchedPaper = null;

        if (settings.IsValid)
        {
            foreach (SysPaperSize size in settings.PaperSizes)
            {
                double currentWidthUm = HundredthInchToMicrometers(size.Width);
                double currentHeightUm = HundredthInchToMicrometers(size.Height);

                double curMinUm = Math.Min(currentWidthUm, currentHeightUm);
                double curMaxUm = Math.Max(currentWidthUm, currentHeightUm);

                double minDiff = Math.Abs(curMinUm - minUm);
                double maxDiff = Math.Abs(curMaxUm - maxUm);

                if (minDiff < bestDiffUm && maxDiff < bestDiffUm)
                {
                    bestDiffUm = Math.Max(minDiff, maxDiff);

                    matchedPaper = size;

                    if (bestDiffUm < 1000)
                    {
                        break;
                    }
                }
            }
        }

        return matchedPaper;
    }


    private static double HundredthInchToMicrometers(int value) => Math.Round(value * HundredthInchToUm, MidpointRounding.AwayFromZero);

    private static double MillimetersToMicrometers(double value) => Math.Round(value * 1000, MidpointRounding.AwayFromZero);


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

                throw new InvalidOperationException($"AddForm failed for '{formatName}' on '{printerName}'. Win32 error: {lastErr}.");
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
