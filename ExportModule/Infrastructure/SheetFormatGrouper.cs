using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Infrastructure;

/// <summary>Группирует листы по формату и ориентации.</summary>
public static class SheetFormatGrouper
{
    internal const int SheetSizeToleranceMm = 5;

    private static readonly (double MinMm, double MaxMm, string Name)[] IsoFormats =
    [
        // ГОСТ/ISO A.
        (841, 1189, "A0"),
        (594, 841, "A1"),
        (420, 594, "A2"),
        (297, 420, "A3"),
        (210, 297, "A4"),
        // Удлинённые ГОСТ.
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

    /// <summary>Группирует листы.</summary>
    public static IReadOnlyList<SheetFormatGroup> Group(IReadOnlyCollection<SheetModel> sheets, ILogger logger)
    {
        Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups = [];

        foreach (SheetModel sheet in sheets)
        {
            if (TryNormalizeSheetSize(sheet, out double minSide, out double maxSide))
            {
                sheet.MinSideMm = minSide;
                sheet.MaxSideMm = maxSide;

                // ГОСТ-группа печатается по эталону.
                (string formatName, double canonMinMm, double canonMaxMm) = ResolveFormat(minSide, maxSide);

                SheetFormatGroup group = GetOrCreateGroup(groups, formatName, canonMinMm, canonMaxMm, sheet.Orientation);

                group.Sheets.Add(sheet);

                logger.LogDebug("Sheet {Number}: {RawW:F1}x{RawH:F1} -> {Format} {Orientation}",
                    sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm, formatName, sheet.Orientation);
            }
            else
            {
                logger.LogWarning("Sheet {Sheet}: invalid size {Width}x{Height}mm", sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm);
                continue;
            }
        }

        List<SheetFormatGroup> result = [.. groups.Values];

        logger.LogInformation("Sheet groups: {SheetCount} sheets, {GroupCount} groups", sheets.Count, result.Count);

        if (logger.IsEnabled(LogLevel.Debug))
        {
            string breakdown = string.Join("; ", result.Select(g => $"{g.FormatName} {g.Orientation}={g.Sheets.Count}"));
            logger.LogDebug("Groups: {Breakdown}", breakdown);
        }

        return result;
    }

    /// <summary>Определяет ГОСТ-формат или Custom.</summary>
    private static (string Name, double MinMm, double MaxMm) ResolveFormat(double minSide, double maxSide)
    {
        foreach ((double minMm, double maxMm, string name) in IsoFormats)
        {
            if (IsApproximatelyEqual(minSide, minMm) && IsApproximatelyEqual(maxSide, maxMm))
            {
                return (name, minMm, maxMm);
            }
        }

        double minRounded = Math.Round(minSide, MidpointRounding.AwayFromZero);
        double maxRounded = Math.Round(maxSide, MidpointRounding.AwayFromZero);
        return ($"Custom {minRounded} x {maxRounded}", minSide, maxSide);
    }


    internal static string CustomFormatName(double minMm, double maxMm)
    {
        double minRounded = Math.Round(minMm, MidpointRounding.AwayFromZero);
        double maxRounded = Math.Round(maxMm, MidpointRounding.AwayFromZero);
        return $"Custom {minRounded} x {maxRounded}";
    }

    private static bool IsApproximatelyEqual(double value, double target) => Math.Abs(value - target) < SheetSizeToleranceMm;

    /// <summary>Нормализует размер листа.</summary>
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

    private static SheetFormatGroup GetOrCreateGroup(Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups,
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
