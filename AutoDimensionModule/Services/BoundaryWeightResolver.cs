using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class BoundaryWeightResolver
{
    private const int BrickworkMinLayerCount = 3;

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    // Видимость на виде сворачивается в вес Invisible (view.IsElementVisibleInView).
    // Разделитель → Invisible; не Wall (колонны, перекрытия, стены «на месте») → Auxiliary; стена — по типу.
    public static BoundaryWeight Resolve(Element? element, View view)
    {
        if (element is null || !view.IsElementVisibleInView(element))
        {
            return BoundaryWeight.Invisible;
        }

        if (element.Category?.Id == _roomSeparationCategoryId)
        {
            return BoundaryWeight.Invisible;
        }

        if (element is not Wall wall)
        {
            return BoundaryWeight.Auxiliary;
        }

        return WeightFromWallType(wall);
    }

    // Витраж не отдаёт Wall.Width.
    public static bool IsCurtain(Wall wall) =>
        wall.WallType?.Kind == WallKind.Curtain;

    // Составная — раньше порогов утеплителя: её Wall.Width API не гарантирует.
    private static BoundaryWeight WeightFromWallType(Wall wall)
    {
        WallType? type = wall.WallType;
        if (type is null || type.Kind == WallKind.Curtain)
        {
            return BoundaryWeight.Auxiliary;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool isStacked = type.Kind == WallKind.Stacked;
        CompoundStructure? structure = type.GetCompoundStructure();
        bool isInsulation = widthMm <= DimensionThresholds.InsulationByWidthMaxMm
            || (widthMm <= DimensionThresholds.InsulationLayersByWidthMaxMm && IsInsulationOnly(structure));
        if (!isStacked && isInsulation)
        {
            return BoundaryWeight.Insulation;
        }

        if (widthMm > DimensionThresholds.BrickworkByWidthMaxMm)
        {
            return BoundaryWeight.Auxiliary;
        }

        if (isStacked
            || !HasStructuralMaterial(type)
            || CountPhysicalLayers(structure) >= BrickworkMinLayerCount)
        {
            return BoundaryWeight.Brickwork;
        }

        return BoundaryWeight.Auxiliary;
    }

    // Все слои с толщиной — «Термическая/воздушная прослойка»; мембрана (толщина 0) не в счёт.
    private static bool IsInsulationOnly(CompoundStructure? structure) =>
        structure?.GetLayers()
            .Where(static layer => layer.Width > 0)
            .All(static layer => layer.Function == MaterialFunctionAssignment.Insulation) == true;

    private static int CountPhysicalLayers(CompoundStructure? structure) =>
        structure?.GetLayers().Count(static layer => layer.Width > 0) ?? 0;

    private static bool HasStructuralMaterial(WallType type) =>
        type.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId() is { } id
        && id != ElementId.InvalidElementId;
}
