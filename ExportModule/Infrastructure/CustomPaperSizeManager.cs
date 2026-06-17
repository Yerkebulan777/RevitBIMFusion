using ExportModule.Configuration;
using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Collections.Concurrent;
using System.Globalization;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>
/// Группировка листов по физическому формату и поиск/создание форматов бумаги
/// на уровне драйвера принтера (WinSpool).
/// Размеры хранятся в микрометрах (µm); сравнение в <see cref="FindPaper"/> идёт в тех же единицах.
/// <c>PrinterPdfConfig.SheetSizeTolerance</c> (мм) — допуск по каждой стороне при поиске
/// существующего формата в драйвере принтера и ISO-сопоставлении.
/// </summary>
public sealed class CustomPaperSizeManager(ILogger<CustomPaperSizeManager> logger, PrinterPdfConfig config)
{
    private readonly ConcurrentDictionary<(string PrinterName, double MinUm, double MaxUm), SysPaperSize> _lookupCache = new();

    private const string GlobalMutexName = "Global\\{{{AddPrinterFormat}}}";
    private readonly int _toleranceUm = config.SheetSizeTolerance * 1000;
    private readonly int _toleranceMm = config.SheetSizeTolerance;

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

    /// <summary>
    /// Группирует листы по формату. Возвращает непустой список, либо пустой (если на входе пусто).
    /// </summary>
    /// <param name="sheets">Листы, уже отсортированные по SheetNumber.</param>
    public IReadOnlyList<SheetFormatGroup> Group(IReadOnlyList<SheetModel> sheets)
    {
        if (sheets is null)
        {
            throw new ArgumentNullException(nameof(sheets));
        }
        if (sheets.Count == 0)
        {
            return [];
        }

        Dictionary<string, SheetFormatGroup> groups = new(StringComparer.OrdinalIgnoreCase);

        foreach (SheetModel sheet in sheets)
        {
            if (IsValidSheetSize(sheet, out double minSide, out double maxSide))
            {
                string formatName = ResolveFormatName(minSide, maxSide);
                SheetFormatGroup group = GetOrCreateGroup(groups, formatName, sheet, minSide, maxSide);
                group.Sheets.Add(sheet);
            }
        }

        List<SheetFormatGroup> result = [.. groups.Values];
        logger.LogInformation("Grouped {SheetCount} sheets into {GroupCount} format groups", sheets.Count, result.Count);
        return result;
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

    private string ResolveFormatName(double minSide, double maxSide)
    {
        if (TryFindPaperSize(config.PrinterName, minSide, maxSide, out SysPaperSize? paperSize) && !string.IsNullOrEmpty(paperSize?.PaperName))
        {
            logger.LogInformation("Found existing paper size for {Min}x{Max}mm on printer '{Printer}'", minSide, maxSide, config.PrinterName);
            return paperSize!.PaperName;
        }

        return minSide switch
        {
            double _ when IsApproximatelyEqual(minSide, 841) && IsApproximatelyEqual(maxSide, 1189) => "A0",
            double _ when IsApproximatelyEqual(minSide, 594) && IsApproximatelyEqual(maxSide, 841) => "A1",
            double _ when IsApproximatelyEqual(minSide, 420) && IsApproximatelyEqual(maxSide, 594) => "A2",
            double _ when IsApproximatelyEqual(minSide, 297) && IsApproximatelyEqual(maxSide, 420) => "A3",
            double _ when IsApproximatelyEqual(minSide, 210) && IsApproximatelyEqual(maxSide, 297) => "A4",

            _ => $"Custom {minSide.ToString("F0", CultureInfo.InvariantCulture)} x {maxSide.ToString("F0", CultureInfo.InvariantCulture)}"
        };
    }

    private bool IsApproximatelyEqual(double value, double target) => Math.Abs(value - target) < _toleranceMm;

    /// <summary>
    /// Нормализует размеры листа: short side, long side, оба округлены до целых мм.
    /// Округление — для устойчивости к дробным значениям из TitleBlock.
    /// </summary>
    private static bool IsValidSheetSize(SheetModel sheet, out double minSide, out double maxSide)
    {
        bool isValid = sheet.WidthInMm > 0 && sheet.HeightInMm > 0;

        minSide = 0;
        maxSide = 0;

        if (isValid)
        {
            minSide = Math.Round(Math.Min(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
            maxSide = Math.Round(Math.Max(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
        }

        return isValid;
    }

    private static SheetFormatGroup GetOrCreateGroup(
        Dictionary<string, SheetFormatGroup> groups,
        string formatName,
        SheetModel firstSheet,
        double minSide,
        double maxSide)
    {
        if (groups.TryGetValue(formatName, out SheetFormatGroup? existing))
        {
            return existing;
        }

        SheetFormatGroup created = new()
        {
            FormatName = formatName,
            MinSideMm = minSide,
            MaxSideMm = maxSide,
            Orientation = firstSheet.Orientation,
            IsColorEnabled = firstSheet.IsColorEnabled,
        };
        groups[formatName] = created;
        return created;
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
