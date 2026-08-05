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
    private static readonly double _offBelowWidthFoot =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallMinWidthMm);

    private static readonly double _onFromWidthFoot =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallOnMinWidthMm);

    private static readonly double _offAboveLengthFoot =
        UnitManager.MmToFoot(DimensionThresholds.RoomBoundingWallMinLengthMm);

    /// <summary>
    /// Меняет WALL_ATTR_ROOM_BOUNDING по толщине.
    /// Возвращает стены, у которых Room Bounding реально выключен на этом шаге (для красной debug-оси).
    /// ЭТО ДЕБАГ при RELEASE НАДО Транзакцию откатить после получения границ помещения.
    /// </summary>
    public static IReadOnlyList<Wall> Apply(IEnumerable<Element> elements, Document doc, ILogger? logger = null)
    {
        int thick = 0;
        int thin = 0;
        int curtain = 0;
        int grouped = 0;
        int insulation = 0;

        int changed = 0;
        var disabled = new List<Wall>();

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
                        bool? want = null;

                        if (WallInsulationHelper.IsInsulationWall(wall))
                        {
                            want = true;
                            insulation++;
                        }
                        else if (wall.Width < _offBelowWidthFoot
                                 && wall.Location is LocationCurve { Curve: Curve curve }
                                 && curve.Length > _offAboveLengthFoot)
                        {
                            want = false;
                            thin++;
                        }
                        else if (wall.Width >= _onFromWidthFoot)
                        {
                            want = true;
                            thick++;
                        }

                        if (want is not null && param.Set(want.Value ? 1 : 0))
                        {
                            changed++;

                            if (!want.Value)
                            {
                                disabled.Add(wall);
                            }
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
            "Шаг 1.5: Room Bounding — изменено {Changed} (толстых {Thick} ≥ {OnMm} мм, тонких {Thin} < {OffMm} мм и длиннее {LenMm} мм, " +
            "утеплитель {Insulation}), выключено={Disabled}, витражей {Curtain} (skip), в группах {Grouped} (skip)",
            changed,
            thick,
            DimensionThresholds.RoomBoundingWallOnMinWidthMm,
            thin,
            DimensionThresholds.RoomBoundingWallMinWidthMm,
            DimensionThresholds.RoomBoundingWallMinLengthMm,
            insulation,
            disabled.Count,
            curtain,
            grouped);

        return disabled;
    }
}
