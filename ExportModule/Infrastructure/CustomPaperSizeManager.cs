using Autodesk.Revit.DB;
using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Collections.Concurrent;
using System.Globalization;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>
/// Группировка листов по физическому формату, ориентации и цветности, а также поиск/создание форматов бумаги
/// на уровне драйвера принтера (WinSpool).
/// Размеры хранятся в микрометрах (µm); сравнение в <see cref="FindPaper"/> идёт в тех же единицах.
/// Допуск 5 мм по каждой стороне при поиске существующего формата в драйвере принтера и ISO-сопоставлении.
/// </summary>
public sealed class CustomPaperSizeManager(ILogger<CustomPaperSizeManager> logger)
{
    private readonly ConcurrentDictionary<(string PrinterName, double MinUm, double MaxUm), SysPaperSize> _lookupCache = new();

    private static readonly (double MinMm, double MaxMm, string Name)[] _isoFormats =
    [
        (841, 1189, "A0"),
        (594, 841, "A1"),
        (420, 594, "A2"),
        (297, 420, "A3"),
        (210, 297, "A4"),
    ];

    private const string GlobalMutexName = "Global\\{{{AddPrinterFormat}}}";
    private const int SheetSizeToleranceMm = 5;
    private const int _toleranceUm = SheetSizeToleranceMm * 1000;
    private const int _toleranceMm = SheetSizeToleranceMm;

    private const int TimeoutMs = 100;

    /// <summary>
    /// Группирует листы по формату. Возвращает непустой список, либо пустой (если на входе пусто).
    /// </summary>
    /// <param name="sheets">Листы, уже отсортированные по SheetNumber.</param>
    /// <param name="printerName">Имя принтера для поиска существующих PaperSize в драйвере.</param>
    public IReadOnlyList<SheetFormatGroup> Group(IReadOnlyList<SheetModel> sheets, string printerName)
    {
        if (sheets is null)
        {
            throw new ArgumentNullException(nameof(sheets));
        }
        if (sheets.Count == 0)
        {
            return [];
        }

        Dictionary<(string FormatName, PageOrientationType Orientation, bool IsColorEnabled), SheetFormatGroup> groups = [];

        foreach (SheetModel sheet in sheets)
        {
            if (IsValidSheetSize(sheet, out double minSide, out double maxSide))
            {
                string formatName = ResolveFormatName(printerName, minSide, maxSide);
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
        paperSize = GetCachedOrFind(printerName, minUm, maxUm);
        if (paperSize is null && CreatePaperFormat(printerName, minUm, maxUm))
        {
            paperSize = GetCachedOrFind(printerName, minUm, maxUm);
        }

        return paperSize is not null;
    }

    public bool TryFindPaperSize(string printerName, double widthMm, double heightMm, out SysPaperSize? paperSize)
    {
        (double minUm, double maxUm) = ToMicrometers(widthMm, heightMm);
        paperSize = GetCachedOrFind(printerName, minUm, maxUm);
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

    private string ResolveFormatName(string printerName, double minSide, double maxSide)
    {
        if (TryFindPaperSize(printerName, minSide, maxSide, out SysPaperSize? paperSize) && !string.IsNullOrEmpty(paperSize?.PaperName))
        {
            logger.LogInformation("Found existing paper size for {Min}x{Max}mm on printer '{Printer}'", minSide, maxSide, printerName);
            return paperSize!.PaperName;
        }

        foreach ((double minMm, double maxMm, string name) in _isoFormats)
        {
            if (IsApproximatelyEqual(minSide, minMm) && IsApproximatelyEqual(maxSide, maxMm))
            {
                return name;
            }
        }

        return $"Custom {minSide.ToString("F0", CultureInfo.InvariantCulture)} x {maxSide.ToString("F0", CultureInfo.InvariantCulture)}";
    }

    private static bool IsApproximatelyEqual(double value, double target) => Math.Abs(value - target) < _toleranceMm;

    /// <summary>
    /// Нормализует размеры листа: short side, long side, оба округлены до целых мм.
    /// Округление — для устойчивости к дробным значениям из TitleBlock.
    /// </summary>
    private static bool IsValidSheetSize(SheetModel sheet, out double minSide, out double maxSide)
    {
        if (sheet.WidthInMm <= 0 || sheet.HeightInMm <= 0)
        {
            minSide = maxSide = 0;
            return false;
        }

        minSide = Math.Round(Math.Min(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
        maxSide = Math.Round(Math.Max(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
        return true;
    }

    private static SheetFormatGroup GetOrCreateGroup(
        Dictionary<(string FormatName, PageOrientationType Orientation, bool IsColorEnabled), SheetFormatGroup> groups,
        string formatName,
        SheetModel firstSheet,
        double minSide,
        double maxSide)
    {
        (string formatName, PageOrientationType Orientation, bool IsColorEnabled) key = (formatName, firstSheet.Orientation, firstSheet.IsColorEnabled);

        if (groups.TryGetValue(key, out SheetFormatGroup? existing))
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
        groups[key] = created;
        return created;
    }

    /// <summary>
    /// Поиск PaperSize → размер с минимальным допуском.
    /// </summary>
    private static SysPaperSize? FindPaper(string printerName, double minUm, double maxUm)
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
