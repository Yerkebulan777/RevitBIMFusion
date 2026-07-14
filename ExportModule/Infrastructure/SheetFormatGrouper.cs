using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Infrastructure;

/// <summary>Группирует листы по формату и ориентации.</summary>
public static class SheetFormatGrouper
{
    internal const int SheetSizeToleranceMm = 3;

    /// <summary>Канонический размер ISO/ГОСТ формата.</summary>
    private sealed record IsoFormat(string Name, double MinMm, double MaxMm);

    private static readonly IsoFormat[] _isoFormats =
    [
        // ГОСТ/ISO A.
        new("A0", 841, 1189),
        new("A1", 594, 841),
        new("A2", 420, 594),
        new("A3", 297, 420),
        new("A4", 210, 297),
        // Удлинённые ГОСТ.
        new("A1x3", 841, 1783),
        new("A1x4", 841, 2378),
        new("A2x3", 594, 1261),
        new("A2x4", 594, 1682),
        new("A2x5", 594, 2102),
        new("A3x3", 420, 891),
        new("A3x4", 420, 1189),
        new("A4x3", 297, 630),
        new("A4x4", 297, 841),
        new("A4x5", 297, 1051),
        new("A4x6", 297, 1261),
        new("A4x7", 297, 1471),
        new("A4x8", 297, 1682),
        new("A4x9", 297, 1892),
    ];

    /// <summary>Группирует листы.</summary>
    public static IReadOnlyList<SheetFormatGroup> Group(IReadOnlyCollection<SheetModel> sheets, ILogger logger)
    {
        Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups = [];

        foreach (SheetModel sheet in sheets)
        {
            if (sheet.WidthInMm > SheetSizeToleranceMm && sheet.HeightInMm > SheetSizeToleranceMm)
            {
                double minSide = Math.Round(Math.Min(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);
                double maxSide = Math.Round(Math.Max(sheet.WidthInMm, sheet.HeightInMm), MidpointRounding.AwayFromZero);

                sheet.MinSideMm = minSide;
                sheet.MaxSideMm = maxSide;

                IsoFormat? format = ResolveFormat(minSide, maxSide);
                string formatName = format?.Name ?? CustomFormatName(minSide, maxSide);
                SheetFormatGroup group = GetOrCreateGroup(groups, formatName, format?.MinMm ?? minSide, format?.MaxMm ?? maxSide, sheet.Orientation);

                logger.LogDebug("Sheet {RawW:F1}x{RawH:F1} -> {Format} {Orientation}", sheet.WidthInMm, sheet.HeightInMm, formatName, sheet.Orientation);

                group.Sheets.Add(sheet);
            }
        }

        List<SheetFormatGroup> result = [.. groups.Values];

        logger.LogInformation("Sheet groups: {SheetCount} sheets, {GroupCount} groups", sheets.Count, result.Count);

        return result;
    }

    private static IsoFormat? ResolveFormat(double minSide, double maxSide) =>
        Array.Find(_isoFormats, f => IsApproximatelyEqual(minSide, f.MinMm) && IsApproximatelyEqual(maxSide, f.MaxMm));

    internal static string CustomFormatName(double minMm, double maxMm) => $"Custom {minMm} x {maxMm}";

    private static bool IsApproximatelyEqual(double value, double target) => Math.Abs(value - target) < SheetSizeToleranceMm;

    private static SheetFormatGroup GetOrCreateGroup(Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> groups, string formatName, double minMm, double maxMm, PageOrientationType orientation)
    {
        (string formatName, PageOrientationType Orientation) key = (formatName, orientation);

        if (groups.TryGetValue(key, out SheetFormatGroup? existing))
        {
            return existing;
        }

        SheetFormatGroup created = new()
        {
            Orientation = orientation,
            FormatName = formatName,
            MinSideMm = minMm,
            MaxSideMm = maxMm,
        };

        groups[key] = created;

        return created;
    }
}
