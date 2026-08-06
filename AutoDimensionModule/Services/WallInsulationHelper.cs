using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Стена-утеплитель: толщина в окне
/// [<see cref="DimensionThresholds.InsulationWallMinWidthMm"/>,
/// <see cref="DimensionThresholds.InsulationWallMaxWidthMm"/>]
/// и слой <see cref="MaterialFunctionAssignment.Insulation"/>
/// (в UI: Теплоизоляция / Воздушный зазор).
/// </summary>
public static class WallInsulationHelper
{
    public static bool IsInsulationWall(Wall wall)
    {
        // Сравнение по целым мм (FootToWholeMm) — как в шаге 1.5: границы окна 50/150 мм
        // не должны «съедать» стены из-за погрешности double в футах.
        double widthMm = UnitManager.FootToWholeMm(wall.Width);

        if (widthMm is < DimensionThresholds.InsulationWallMinWidthMm
            or > DimensionThresholds.InsulationWallMaxWidthMm)
        {
            return false;
        }

        CompoundStructure? structure = wall.WallType?.GetCompoundStructure();

        if (structure is null)
        {
            return false;
        }

        foreach (CompoundStructureLayer layer in structure.GetLayers())
        {
            if (layer.Function == MaterialFunctionAssignment.Insulation)
            {
                return true;
            }
        }

        return false;
    }
}
