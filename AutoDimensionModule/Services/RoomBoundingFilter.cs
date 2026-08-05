using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 1.5: фильтрация Room Bounding стен по толщине до просчёта границ помещений.
/// Утеплитель (<see cref="WallInsulationHelper"/>) — всегда on.
/// Витражи (WallKind.Curtain) и стены в Model Group не трогаются.
/// </summary>
public static class RoomBoundingFilter
{
    private static readonly double _minWidthFoot = UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallMinWidthMm);

    /// <summary>
    /// Меняет WALL_ATTR_ROOM_BOUNDING по толщине. Возвращает число изменённых стен.
    /// ЭТО ДЕБАГ при RELASE НАДО Транзакцию откатить после получения границ помещения.  
    /// </summary>
    public static void Apply(IEnumerable<Element> elements, Document doc, ILogger? logger = null)
    {
        int thick = 0;
        int thin = 0;
        int curtain = 0;
        int grouped = 0;
        int insulation = 0;
        int exactThreshold = 0;

        int changed = 0;

        _ = TransactionHelper.CreateTransaction(doc, "Apply room-bounding wall filter", () =>
        {
            foreach (Element element in elements)
            {
                if (element is Wall wall)
                {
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

                    if (param is not null)
                    {
                        bool want = false; // true — включить, false — выключить

                        if (WallInsulationHelper.IsInsulationWall(wall))
                        {
                            want = true;
                            insulation++;
                        }
                        else if (Math.Abs(wall.Width - _minWidthFoot) < 0)
                        {
                            exactThreshold++;
                        }
                        else if (wall.Width > _minWidthFoot)
                        {
                            want = true;
                            thick++;
                        }
                        else
                        {
                            thin++;
                        }

                        if (param.Set(want ? 1 : 0))
                        {
                            changed++;
                        }
                    }
                }
            }

            if (changed > 0)
            {
                doc.Regenerate();
            }

        }, logger);

        logger?.LogInformation(
            "Шаг 1.5: Room Bounding — изменено {Changed} (толстых {Thick} > {MinMm} мм, тонких {Thin}, " +
            "утеплитель {Insulation}, ≈порог {ExactThreshold} skip), витражей {Curtain} (skip), " +
            "в группах {Grouped} (skip)",
            changed,
            thick,
            DimensionThresholds.RoomBoundingWallMinWidthMm,
            thin,
            insulation,
            exactThreshold,
            curtain,
            grouped);
    }
}
