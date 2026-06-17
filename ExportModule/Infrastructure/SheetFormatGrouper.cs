using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;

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
public sealed class SheetFormatGrouper(ILogger<SheetFormatGrouper> logger)
{
    private static readonly (string Name, int MinSideMm, int MaxSideMm)[] IsoFormats =
    [
        ("A0", 841, 1189),
        ("A1", 594, 841),
        ("A2", 420, 594),
        ("A3", 297, 420),
        ("A4", 210, 297),
    ];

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
            if (!TryNormalize(sheet, toleranceMm, out double minSide, out double maxSide))
            {
                logger.LogWarning(
                    "Skipping sheet {Sheet} — invalid dimensions {Width}x{Height}mm",
                    sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm);
                continue;
            }

            string formatName = ResolveFormatName(minSide, maxSide, toleranceMm);
            SheetFormatGroup group = GetOrCreateGroup(groups, formatName, sheet, minSide, maxSide);
            group.Sheets.Add(sheet);
        }

        List<SheetFormatGroup> result = [.. groups.Values];
        logger.LogInformation(
            "Grouped {SheetCount} sheets into {GroupCount} format groups",
            sheets.Count, result.Count);
        return result;
    }

    /// <summary>
    /// Сопоставляет (min, max) с ISO форматом. Если не попадает в A0-A4 в пределах
    /// допуска — возвращает <c>"Custom {min} x {max}"</c>.
    /// </summary>
    public static string ResolveFormatName(double minSideMm, double maxSideMm, int toleranceMm)
    {
        foreach ((string name, int isoMin, int isoMax) in IsoFormats)
        {
            if (Math.Abs(minSideMm - isoMin) <= toleranceMm
                && Math.Abs(maxSideMm - isoMax) <= toleranceMm)
            {
                return name;
            }
        }

        return string.Format(CultureInfo.InvariantCulture, "Custom {0:F0} x {1:F0}", minSideMm, maxSideMm);
    }

    /// <summary>
    /// Нормализует размеры листа: short side, long side, оба округлены вверх до <paramref name="toleranceMm"/>.
    /// Округление — для устойчивости к дробным значениям из TitleBlock.
    /// </summary>
    private static bool TryNormalize(SheetModel sheet, int toleranceMm, out double minSide, out double maxSide)
    {
        if (sheet.WidthInMm <= 0 || sheet.HeightInMm <= 0)
        {
            minSide = 0;
            maxSide = 0;
            return false;
        }

        minSide = Math.Ceiling(Math.Min(sheet.WidthInMm, sheet.HeightInMm) / toleranceMm) * toleranceMm;
        maxSide = Math.Ceiling(Math.Max(sheet.WidthInMm, sheet.HeightInMm) / toleranceMm) * toleranceMm;
        return true;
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
