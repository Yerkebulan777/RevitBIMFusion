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
    private static readonly double _onFromWidthFoot =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm);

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
                    curtain++;
                    continue;
                }

                // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
                if (wall.GroupId != ElementId.InvalidElementId)
                {
                    grouped++;
                    continue;
                }

                Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
                if (param is null)
                {
                    continue;
                }

                bool enable = false;

                if (WallInsulationHelper.IsInsulationWall(wall))
                {
                    enable = true;
                    insulation++;
                }
                else if (wall.Width >= _onFromWidthFoot)
                {
                    enable = true;
                    thick++;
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
}
