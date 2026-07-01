using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;

namespace ExportModule.Infrastructure;

/// <summary>
/// Группировка листов по физическому формату (ГОСТ 2.301-68 A0-A4 и кратные, либо Custom WxH)
/// и ориентации. Размер группы — канонический по ГОСТ: для стандартного формата используются
/// эталонные мм из <see cref="_isoFormats"/>, чтобы печатаемый размер не зависел от погрешности
/// конкретного листа и от порядка обхода; для Custom — фактические мм листа.
/// </summary>
public static class SheetFormatGrouper
{
    private static readonly (double MinMm, double MaxMm, string Name)[] _isoFormats =
    [
        // Базовые форматы ГОСТ 2.301-68 (ISO A-серия).
        (841, 1189, "A0"),
        (594, 841, "A1"),
        (420, 594, "A2"),
        (297, 420, "A3"),
        (210, 297, "A4"),
        // Форматы увеличенной длины ГОСТ 2.301-68 (кратные от А1, А2, А3 и А4).
        // Длинная сторона базового формата сохраняется; размеры — из Таблицы 2 ГОСТ 2.301-68.
        (841, 1783, "A1x3"),
        (841, 2378, "A1x4"),
        (594, 1261, "A2x3"),
        (594, 1682, "A2x4"),
        (594, 2102, "A2x5"),
        (420, 891, "A3x3"),
        (420, 1189, "A3x4"),
        (297, 630, "A4x3"),
        (297, 841, "A4x4"),
        (297, 1051, "A4x5"),
        (297, 1261, "A4x6"),
        (297, 1471, "A4x7"),
        (297, 1682, "A4x8"),
        (297, 1892, "A4x9"),
    ];

    private const int SheetSizeToleranceMm = 5;

    /// <summary>Группирует листы по формату.</summary>
    public static IReadOnlyList<SheetFormatGroup> Group(IReadOnlyCollection<SheetModel> sheets, ILogger logger)
    {
        Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups = [];

        foreach (SheetModel sheet in sheets)
        {
            if (!TryNormalizeSheetSize(sheet, out double minSide, out double maxSide))
            {
                logger.LogWarning("Skipping sheet {Sheet}: invalid size W={Width}mm H={Height}mm", sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm);
                continue;
            }

            sheet.MinSideMm = minSide;
            sheet.MaxSideMm = maxSide;

            // Размер группы = эталон ГОСТ (если матч) — печатаемый PDF не зависит от
            // погрешности конкретного листа и от порядка обхода. Для Custom — фактические мм.
            (string formatName, double canonMinMm, double canonMaxMm) = ResolveFormat(minSide, maxSide);
            SheetFormatGroup group = GetOrCreateGroup(groups, formatName, canonMinMm, canonMaxMm, sheet.Orientation);
            group.Sheets.Add(sheet);

            logger.LogDebug("Sheet {Sheet}: raw {RawW:F1}x{RawH:F1}mm -> {MinSide:F0}x{MaxSide:F0}mm ({Orientation}) -> format {Format}",
                sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm, minSide, maxSide, sheet.Orientation, formatName);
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

    /// <summary>
    /// Разрешает формат листа по ГОСТ 2.301-68 с допуском. Возвращает имя и канонические
    /// размеры: для стандартного формата — эталонные мм (точный печатаемый размер),
    /// для нестандартного — "Custom WxH" и фактические мм листа.
    /// </summary>
    private static (string Name, double MinMm, double MaxMm) ResolveFormat(double minSide, double maxSide)
    {
        foreach ((double minMm, double maxMm, string name) in _isoFormats)
        {
            if (IsApproximatelyEqual(minSide, minMm) && IsApproximatelyEqual(maxSide, maxMm))
            {
                return (name, minMm, maxMm);
            }
        }

        string customName = $"Custom {minSide.ToString("F0", CultureInfo.InvariantCulture)} x {maxSide.ToString("F0", CultureInfo.InvariantCulture)}";
        return (customName, minSide, maxSide);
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

    private static SheetFormatGroup GetOrCreateGroup(
        Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups,
        string formatName, double minMm, double maxMm, PageOrientationType orientation)
    {
        (string formatName, PageOrientationType Orientation) key = (formatName, orientation);

        if (groups.TryGetValue(key, out SheetFormatGroup? existing))
        {
            return existing;
        }

        SheetFormatGroup created = new()
        {
            FormatName = formatName,
            MinSideMm = minMm,
            MaxSideMm = maxMm,
            Orientation = orientation,
        };

        groups[key] = created;

        return created;
    }
}
