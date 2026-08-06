using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 1.5: включение Room Bounding у толстых стен и утеплителя до просчёта границ помещений.
/// Выключение RB не выполняется. Витражи (WallKind.Curtain) и стены в Model Group не трогаются.
/// </summary>
public static class RoomBoundingFilter
{
    /// <summary>
    /// Включает WALL_ATTR_ROOM_BOUNDING у толстых стен и утеплителя (не выключает).
    /// </summary>
    public static void Apply(IEnumerable<Element> elements, Document doc, ILogger? logger = null)
    {
        int thick = 0;
        int curtain = 0;
        int grouped = 0;
        int insulation = 0;
        int changed = 0;

        _ = TransactionHelper.CreateTransaction(doc, "Apply room-bounding wall filter", () =>
        {
            foreach (Element element in elements)
            {
                if (element is not Wall wall)
                {
                    continue;
                }

                if (wall.WallType?.Kind == WallKind.Curtain)
                {
                    LogWall(logger, wall, null, "витраж (Curtain) — не трогаем (skip)");
                    curtain++;
                    continue;
                }

                // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
                if (wall.GroupId != ElementId.InvalidElementId)
                {
                    LogWall(logger, wall, null, "в Model Group — не трогаем (иначе Ungroup) (skip)");
                    grouped++;
                    continue;
                }

                Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
                if (param is null)
                {
                    LogWall(logger, wall, null, "нет параметра WALL_ATTR_ROOM_BOUNDING (skip)");
                    continue;
                }

                bool enable = false;

                // Сравнение по целым мм (FootToWholeMm): двойная точность в футах даёт 99.99… мм
                // для стены, которую Revit показывает как «100 мм» — строгое сравнение в футах
                // такую стену не пропускает.
                double widthMm = UnitManager.FootToWholeMm(wall.Width);

                if (WallInsulationHelper.IsInsulationWall(wall))
                {
                    enable = true;
                    insulation++;
                    LogWall(logger, wall, widthMm, "утеплитель — Room Bounding on");
                }
                else if (widthMm >= DimensionThresholds.RoomBoundingWallOnMinWidthMm)
                {
                    enable = true;
                    thick++;
                    LogWall(
                        logger,
                        wall,
                        widthMm,
                        $"толстая (≥ {DimensionThresholds.RoomBoundingWallOnMinWidthMm:F0} мм) — Room Bounding on");
                }
                else
                {
                    LogWall(
                        logger,
                        wall,
                        widthMm,
                        $"тонкая (< {DimensionThresholds.RoomBoundingWallOnMinWidthMm:F0} мм) — не трогаем (skip)");
                }

                if (enable && param.Set(1))
                {
                    changed++;
                }
            }

            if (changed > 0)
            {
                doc.Regenerate();
            }
        }, logger);

        logger?.LogInformation(
            "Шаг 1.5: Room Bounding — включено {Changed} (толстых {Thick} ≥ {OnMm} мм, утеплитель {Insulation}); " +
            "выключение не выполняется; витражей {Curtain} (skip), в группах {Grouped} (skip)",
            changed,
            thick,
            DimensionThresholds.RoomBoundingWallOnMinWidthMm,
            insulation,
            curtain,
            grouped);
    }

    /// <summary>
    /// DBG-лог по каждой стене шага 1.5: id, kind, ширина в целых мм, группа и действие.
    /// Ширина не читается у витражей — <c>Wall.Width</c> для них не поддерживается
    /// (InvalidOperationException), поэтому передаётся <c>null</c> и выводится «-».
    /// </summary>
    private static void LogWall(ILogger? logger, Wall wall, double? widthMm, string action)
    {
        logger?.LogDebug(
            "Шаг 1.5: стена {Id}: kind={Kind}, ширина {WidthMm} мм, группа {GroupId} — {Action}",
            wall.Id,
            wall.WallType?.Kind,
            widthMm?.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            wall.GroupId,
            action);
    }
}
