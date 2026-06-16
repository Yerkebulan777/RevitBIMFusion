using System.Globalization;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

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
    /// <param name="toleranceMm">Допуск в мм для сравнения с ISO (по умолчанию 5).</param>
    public IReadOnlyList<SheetFormatGroup> Group(IReadOnlyList<SheetModel> sheets, int toleranceMm = 5)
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
            if (sheet.WidthInMm <= 0 || sheet.HeightInMm <= 0)
            {
                logger.LogWarning(
                    "Skipping sheet {Sheet} — invalid dimensions {Width}x{Height}mm",
                    sheet.SheetNumber, sheet.WidthInMm, sheet.HeightInMm);
                continue;
            }

            // Нормализация: всегда (min, max) — ориентация определяется отдельно
            double minSide = Math.Min(sheet.WidthInMm, sheet.HeightInMm);
            double maxSide = Math.Max(sheet.WidthInMm, sheet.HeightInMm);

            // Округление до toleranceMm для устойчивости к дробным размерам
            minSide = Math.Ceiling(minSide / toleranceMm) * toleranceMm;
            maxSide = Math.Ceiling(maxSide / toleranceMm) * toleranceMm;

            string formatName = ResolveFormatName(minSide, maxSide, toleranceMm);
            PageOrientationType orientation = sheet.Orientation;

            if (!groups.TryGetValue(formatName, out SheetFormatGroup? group))
            {
                group = new SheetFormatGroup
                {
                    FormatName = formatName,
                    MinSideMm = minSide,
                    MaxSideMm = maxSide,
                    Orientation = orientation,
                    IsColorEnabled = sheet.IsColorEnabled,
                };
                groups[formatName] = group;
            }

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
    public static string ResolveFormatName(double minSideMm, double maxSideMm, int toleranceMm = 5)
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
}
