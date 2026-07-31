using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Стена-утеплитель: толщина в окне
/// [<see cref="PlanDimensionThresholds.InsulationWallMinWidthMm"/>,
/// <see cref="PlanDimensionThresholds.InsulationWallMaxWidthMm"/>]
/// и слой <see cref="MaterialFunctionAssignment.Insulation"/>
/// (в UI: Теплоизоляция / Воздушный зазор).
/// </summary>
public static class WallInsulationHelper
{
    public static bool IsInsulationWall(Wall wall)
    {
        double widthMm = UnitManager.FootToMm(wall.Width);

        if (widthMm < PlanDimensionThresholds.InsulationWallMinWidthMm
            || widthMm > PlanDimensionThresholds.InsulationWallMaxWidthMm)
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
