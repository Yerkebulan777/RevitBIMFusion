using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;

namespace ExportModule.Infrastructure;

/// <summary>Группировка листов по физическому формату (ISO A0-A4 или Custom WxH) и ориентации.</summary>
public static class SheetFormatGrouper
{
    private static readonly (double MinMm, double MaxMm, string Name)[] _isoFormats =
    [
        (841, 1189, "A0"),
        (594, 841, "A1"),
        (420, 594, "A2"),
        (297, 420, "A3"),
        (210, 297, "A4"),
    ];

    private const int SheetSizeToleranceMm = 5;

    /// <summary>Группирует листы по формату.</summary>
    public static IReadOnlyList<SheetFormatGroup> Group(IReadOnlyCollection<SheetModel> sheets, ILogger logger)
    {
        Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups = [];

        foreach (SheetModel sheet in sheets)
        {
            if (TryNormalizeSheetSize(sheet, out double minSide, out double maxSide))
            {
                sheet.MinSideMm = minSide;
                sheet.MaxSideMm = maxSide;

                string formatName = ResolveFormatName(minSide, maxSide);
                SheetFormatGroup group = GetOrCreateGroup(groups, formatName, sheet);
                group.Sheets.Add(sheet);

                logger.LogDebug("Sheet {Sheet}: raw {RawW:F1}x{RawH:F1}mm -> {MinSide:F0}x{MaxSide:F0}mm ({Orientation}) -> format {Format}",
                    sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm, minSide, maxSide, sheet.Orientation, formatName);
            }
            else
            {
                logger.LogWarning("Skipping sheet {Sheet}: invalid size W={Width}mm H={Height}mm", sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm);
            }
        }

        List<SheetFormatGroup> result = [.. groups.Values];

        logger.LogInformation("Grouped {SheetCount} sheets into {GroupCount} format groups", sheets.Count, result.Count);

        // Состав групп: "A2 Landscape=23; A1 Portrait=10; ..." — диагностика распределения листов по форматам.
        if (logger.IsEnabled(LogLevel.Debug))
        {
            string breakdown = string.Join("; ", result.Select(g => $"{g.FormatName} {g.Orientation}={g.Sheets.Count}"));
            logger.LogDebug("Format groups breakdown: {Breakdown}", breakdown);
        }

        return result;
    }

    private static string ResolveFormatName(double minSide, double maxSide)
    {
        foreach ((double minMm, double maxMm, string name) in _isoFormats)
        {
            if (IsApproximatelyEqual(minSide, minMm) && IsApproximatelyEqual(maxSide, maxMm))
            {
                return name;
            }
        }

        return $"Custom {minSide.ToString("F0", CultureInfo.InvariantCulture)} x {maxSide.ToString("F0", CultureInfo.InvariantCulture)}";
    }

    private static bool IsApproximatelyEqual(double value, double target) => Math.Abs(value - target) < SheetSizeToleranceMm;

    /// <summary>Нормализует размеры листа: short side, long side, оба округлены до целых мм. Возвращает false, если размеры не валидны.</summary>
    private static bool TryNormalizeSheetSize(SheetModel sheet, out double minSide, out double maxSide)
    {
        if (sheet.WidthInMm > SheetSizeToleranceMm && sheet.HeightInMm > SheetSizeToleranceMm)
        {
            minSide = Math.Round(Math.Min(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
            maxSide = Math.Round(Math.Max(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);

            return true;
        }

        minSide = maxSide = 0;
        return false;
    }

    private static SheetFormatGroup GetOrCreateGroup(Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups, string formatName, SheetModel sheet)
    {
        (string formatName, PageOrientationType Orientation) key = (formatName, sheet.Orientation);

        if (groups.TryGetValue(key, out SheetFormatGroup? existing))
        {
            return existing;
        }

        SheetFormatGroup created = new()
        {
            FormatName = formatName,
            MinSideMm = sheet.MinSideMm,
            MaxSideMm = sheet.MaxSideMm,
            Orientation = sheet.Orientation,
        };

        groups[key] = created;

        return created;
    }
}
