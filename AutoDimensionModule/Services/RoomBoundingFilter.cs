using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundingFilter
{
    public static void Apply(IList<Element> elements, ILogger? logger = null)
    {
        if (elements.Count == 0)
        {
            return;
        }

        Document doc = elements[0].Document;
        int thick = 0;
        int insulation = 0;
        int changed = 0;
        var curtainIds = new RoomLineIds();
        var groupedIds = new RoomLineIds();
        var thinIds = new RoomLineIds();
        var noParamIds = new RoomLineIds();

        _ = TransactionHelper.CreateTransaction(doc, "Apply room-bounding wall filter", () =>
        {
            foreach (Element element in elements)
            {
                if (element is not Wall wall)
                {
                    continue;
                }

                string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

                if (BoundaryWeightResolver.MatchesModelGroup(modelGroup, BoundaryWeightResolver.CurtainGroup))
                {
                    curtainIds.Add(wall.Id);
                    continue;
                }

                // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
                if (wall.GroupId != ElementId.InvalidElementId)
                {
                    groupedIds.Add(wall.Id);
                    continue;
                }

                Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
                if (param is null)
                {
                    noParamIds.Add(wall.Id);
                    continue;
                }

                bool enable = false;

                // Сравнение по целым мм — иначе стена «100 мм» в футах (99.99…) не пройдёт порог.
                double widthMm = UnitManager.FootToWholeMm(wall.Width);

                if (BoundaryWeightResolver.MatchesModelGroup(modelGroup, BoundaryWeightResolver.InsulationGroup))
                {
                    enable = true;
                    insulation++;
                }
                else if (widthMm >= DimensionThresholds.RoomBoundingWallOnMinWidthMm)
                {
                    enable = true;
                    thick++;
                }

                if (!enable)
                {
                    thinIds.Add(wall.Id);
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

        logger?.LogDebug(
            "RB включено {Changed}: толстых {Thick}, утеплитель {Insulation}, витражей {Curtain}, в группах {Grouped}",
            changed,
            thick,
            insulation,
            curtainIds.Count,
            groupedIds.Count);
        RoomLineLog.LogIds(logger, "RB-skip curtain", curtainIds.Count, curtainIds);
        RoomLineLog.LogIds(logger, "RB-skip grouped", groupedIds.Count, groupedIds);
        RoomLineLog.LogIds(logger, "RB-skip thin", thinIds.Count, thinIds);
        RoomLineLog.LogIds(logger, "RB-skip no-param", noParamIds.Count, noParamIds);
    }
}
