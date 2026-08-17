using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Шаг 4 периметра: включает Room Bounding у стен, которые должны формировать границы помещений.
/// Пропускает витражи, стены в группах и стены без параметра; тонкие стены не трогает.
/// </summary>
internal static class RoomBoundingFilter
{
    private enum Decision
    {
        Enable,
        Skip
    }

    public static void Apply(IList<Element> elements, DimLog log)
    {
        if (elements.Count == 0)
        {
            return;
        }

        Document doc = elements[0].Document;
        var stats = new Stats();

        _ = TransactionHelper.CreateTransaction(doc, "Apply room-bounding wall filter", () =>
        {
            foreach (Element element in elements)
            {
                if (element is not Wall wall)
                {
                    continue;
                }

                if (Decide(wall, stats) == Decision.Enable)
                {
                    stats._changed++;
                }
            }

            if (stats._changed > 0)
            {
                doc.Regenerate();
            }
        }, log.Logger);

        log.Dbg(
            "RB включено {Changed}: толстых {Thick}, утеплитель {Insulation}, витражей {Curtain}, в группах {Grouped}",
            stats._changed,
            stats._thick,
            stats._insulation,
            stats._curtain,
            stats._grouped);
    }

    /// <summary>Одна стена → одно решение. Порядок проверок: витраж → группа → параметр → толщина/утеплитель.</summary>
    private static Decision Decide(Wall wall, Stats stats)
    {
        string? modelGroup = BoundaryWeightResolver.GetModelGroup(wall);

        if (BoundaryWeightResolver.MatchesModelGroup(modelGroup, BoundaryWeightResolver.CurtainGroup))
        {
            stats._curtain++;
            return Decision.Skip;
        }

        // Изменение члена группы вне Edit Group → Revit предлагает Ungroup.
        if (wall.GroupId != ElementId.InvalidElementId)
        {
            stats._grouped++;
            return Decision.Skip;
        }

        Parameter? param = wall.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING);
        if (param is null)
        {
            stats._noParam++;
            return Decision.Skip;
        }

        // Утеплитель — всегда; иначе по толщине. Сравнение по целым мм,
        // иначе стена «100 мм» в футах (99.99…) не пройдёт порог.
        bool enable = BoundaryWeightResolver.MatchesModelGroup(modelGroup, BoundaryWeightResolver.InsulationGroup);
        if (enable)
        {
            stats._insulation++;
        }
        else if (UnitManager.FootToWholeMm(wall.Width) >= DimensionThresholds.RoomBoundingWallOnMinWidthMm)
        {
            enable = true;
            stats._thick++;
        }

        if (!enable)
        {
            stats._thin++;
            return Decision.Skip;
        }

        return param.Set(1) ? Decision.Enable : Decision.Skip;
    }

    private sealed class Stats
    {
        public int _changed;
        public int _thick;
        public int _insulation;
        public int _curtain;
        public int _grouped;
        public int _thin;
        public int _noParam;
    }
}
