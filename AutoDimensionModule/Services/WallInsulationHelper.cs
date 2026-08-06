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
    public static bool IsInsulationWall(Wall wall)
    {
        // Сравнение по целым мм — как в RoomBoundingFilter: иначе погрешность double
        // «съедает» стены у границ окна (50/150 мм).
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
