using ExportModule.Configuration;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>
/// Группирует <see cref="SheetModel"/> по физическому формату бумаги (ШхВ в мм).
/// Используется <see cref="PrintSettingsManager"/> для per-group настройки печати.
/// <para>
/// Алгоритм (как в референсе <c>PrintHelper.GetData</c>):
/// </para>
/// <list type="number">
///   <item>Нормализовать размеры (короткая сторона, длинная сторона).</item>
///   <item>Сопоставить с ISO форматом (A0–A4) с допуском.</item>
///   <item>Если не ISO — формат <c>"Custom {min} x {max}"</c>.</item>
///   <item>Сгруппировать по ключу (minSide, maxSide).</item>
/// </list>
/// </summary>
public sealed class SheetFormatGrouper(
    ILogger<SheetFormatGrouper> logger,
    PrinterPdfConfig config,
    CustomPaperSizeManager paperSizeManager)
{
    /// <summary>
    /// Группирует листы по формату. Возвращает непустой список, либо пустой (если на входе пусто).
    /// </summary>
    /// <param name="sheets">Листы, уже отсортированные по SheetNumber.</param>
    /// <param name="toleranceMm">Допуск в мм для сравнения с ISO и округления размеров.</param>
    public IReadOnlyList<SheetFormatGroup> Group(IReadOnlyList<SheetModel> sheets, int toleranceMm)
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
                string formatName = ResolveFormatName(minSide, maxSide, toleranceMm);
                SheetFormatGroup group = GetOrCreateGroup(groups, formatName, sheet, minSide, maxSide);
                group.Sheets.Add(sheet);
            }
        }

        List<SheetFormatGroup> result = [.. groups.Values];
        logger.LogInformation("Grouped {SheetCount} sheets into {GroupCount} format groups", sheets.Count, result.Count);
        return result;
    }

    private string ResolveFormatName(double minSide, double maxSide, int toleranceMm)
    {
        if (paperSizeManager.TryFindPaperSize(config.PrinterName, minSide, maxSide, out SysPaperSize? paperSize) && !string.IsNullOrEmpty(paperSize?.PaperName))
        {
            logger.LogInformation("Found existing paper size for {Min}x{Max}mm on printer '{Printer}'", minSide, maxSide, config.PrinterName);
            return paperSize!.PaperName;
        }

        return minSide switch
        {
            double _ when IsApproximatelyEqual(minSide, 841, toleranceMm) && IsApproximatelyEqual(maxSide, 1189, toleranceMm) => "A0",
            double _ when IsApproximatelyEqual(minSide, 594, toleranceMm) && IsApproximatelyEqual(maxSide, 841, toleranceMm) => "A1",
            double _ when IsApproximatelyEqual(minSide, 420, toleranceMm) && IsApproximatelyEqual(maxSide, 594, toleranceMm) => "A2",
            double _ when IsApproximatelyEqual(minSide, 297, toleranceMm) && IsApproximatelyEqual(maxSide, 420, toleranceMm) => "A3",
            double _ when IsApproximatelyEqual(minSide, 210, toleranceMm) && IsApproximatelyEqual(maxSide, 297, toleranceMm) => "A4",

            _ => $"Custom {minSide.ToString("F0", CultureInfo.InvariantCulture)} x {maxSide.ToString("F0", CultureInfo.InvariantCulture)}"
        };
    }

    private static bool IsApproximatelyEqual(double value, double target, int tolerance) => Math.Abs(value - target) < tolerance;

    /// <summary>
    /// Нормализует размеры листа: short side, long side, оба округлены вверх до <paramref name="toleranceMm"/>.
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
}
