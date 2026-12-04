using System.Globalization;

namespace ClashWorksModule.Core;

internal sealed record ClashOpeningSummaryInfo(
    ClashOpeningActionKind Action,
    bool IsWall,
    double WidthMm,
    double HeightMm,
    double ThicknessMm,
    double ElevationMm,
    string LevelName,
    double ClearanceMm,
    long? ExistingId = null,
    string? Warning = null);

internal static class ClashOpeningPresentation
{
    public static string FormatButtonLabel(ClashOpeningActionKind action, ClashOpeningMode mode) =>
        (action, mode) switch
        {
            (ClashOpeningActionKind.Create, ClashOpeningMode.Task) => "Создать задание",
            (ClashOpeningActionKind.Create, ClashOpeningMode.Opening) => "Вырезать отверстие",
            (ClashOpeningActionKind.Update, ClashOpeningMode.Task) => "Обновить задание",
            (ClashOpeningActionKind.Update, ClashOpeningMode.Opening) => "Обновить отверстие",
            (ClashOpeningActionKind.Merge, ClashOpeningMode.Task) => "Объединить задание",
            (ClashOpeningActionKind.Merge, ClashOpeningMode.Opening) => "Объединить отверстие",
            (ClashOpeningActionKind.AlreadyCurrent, ClashOpeningMode.Task) => "Задание актуально",
            (ClashOpeningActionKind.AlreadyCurrent, ClashOpeningMode.Opening) => "Отверстие актуально",
            _ => "Задание / Отверстие",
        };

    public static string FormatSummary(ClashOpeningSummaryInfo info)
    {
        string hostLabel = info.IsWall ? "Стена" : "Плита";
        string dimensions = string.Format(
            CultureInfo.InvariantCulture,
            "{0:0} × {1:0} × {2:0} мм",
            Math.Round(info.WidthMm),
            Math.Round(info.HeightMm),
            Math.Round(info.ThicknessMm));

        double roundedElevation = Math.Round(info.ElevationMm);
        if (roundedElevation == 0)
        {
            roundedElevation = 0;
        }
        string elevationPart = info.IsWall
            ? string.Format(CultureInfo.InvariantCulture, "низ {0}{1:0} мм", roundedElevation >= 0 ? "+" : "", roundedElevation)
            : info.LevelName;

        string actionPart = info.Action switch
        {
            ClashOpeningActionKind.Update => string.Format(CultureInfo.InvariantCulture, "обновление ID {0}", info.ExistingId),
            ClashOpeningActionKind.Merge => string.Format(CultureInfo.InvariantCulture, "объединение с ID {0}", info.ExistingId),
            ClashOpeningActionKind.AlreadyCurrent => string.Format(CultureInfo.InvariantCulture, "уже есть, ID {0}", info.ExistingId),
            _ => string.Format(CultureInfo.InvariantCulture, "зазор {0:0} мм", Math.Round(info.ClearanceMm)),
        };

        string result = $"{hostLabel} · {dimensions} · {elevationPart} · {actionPart}";
        if (!string.IsNullOrWhiteSpace(info.Warning))
        {
            result += $" · {info.Warning}";
        }
        return result;
    }
}
