using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Стена-утеплитель: толщина в окне
/// [<see cref="DimensionThresholds.InsulationWallMinWidthMm"/>,
/// <see cref="DimensionThresholds.InsulationWallMaxWidthMm"/>] и слой
/// <see cref="MaterialFunctionAssignment.Insulation"/> (Теплоизоляция / Воздушный зазор).
/// </summary>
public static class WallInsulationHelper
{
    public static bool IsInsulationWall(Wall wall) => HasLayerFunction(wall, MaterialFunctionAssignment.Insulation);

    /// <summary>Есть ли в <see cref="WallType.GetCompoundStructure"/> слой с заданной функцией материала.</summary>
    public static bool HasLayerFunction(Wall wall, MaterialFunctionAssignment function)
    {
        CompoundStructure? structure = wall.WallType?.GetCompoundStructure();

        if (structure is null)
        {
            return false;
        }

        foreach (CompoundStructureLayer layer in structure.GetLayers())
        {
            if (layer.Function == function)
            {
                return true;
            }
        }

        return false;
    }
}
