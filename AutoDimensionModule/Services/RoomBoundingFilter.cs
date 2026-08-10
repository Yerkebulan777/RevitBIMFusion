using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Включение Room Bounding у толстых стен и утеплителя (без выключения); витражи и Model Group не трогаются.</summary>
public static class RoomBoundingFilter
{
    /// <summary>Включает WALL_ATTR_ROOM_BOUNDING у толстых стен и утеплителя.</summary>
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

                string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

                if (BoundaryWeightResolver.MatchesModelGroup(modelGroup, BoundaryWeightResolver.CurtainGroup))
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
            "RB включено {Changed}: толстых {Thick}, утеплитель {Insulation}, витражей {Curtain}, в группах {Grouped}",
            changed,
            thick,
            insulation,
            curtain,
            grouped);
    }

}
