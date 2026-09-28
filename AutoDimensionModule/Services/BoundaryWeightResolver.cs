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
    public static BoundaryWeight Resolve(Element? element, View view) => ResolveCore(element, view).Weight;

    // Короткая причина принятого веса для лога: толщина/порог, слои, витраж, категория.
    public static string Explain(Element? element, View view) => ResolveCore(element, view).Why;

    // Один проход вместо пары Resolve+Explain.
    public static (BoundaryWeight Weight, string Why) ResolveWithWhy(Element? element, View view) => ResolveCore(element, view);

    private static (BoundaryWeight Weight, string Why) ResolveCore(Element? element, View view)
    {
        if (element is null || !view.IsElementVisibleInView(element))
        {
            return (BoundaryWeight.Invisible, "скрыт на виде");
        }

        if (element.Category?.Id == _roomSeparationCategoryId)
        {
            return (BoundaryWeight.Invisible, "разделитель помещений");
        }

        if (element is not Wall wall)
        {
            return (BoundaryWeight.Auxiliary, "не стена: " + (element.Category?.Name ?? element.GetType().Name));
        }

        return WeightFromWallType(wall);
    }

    // Имя типа элемента для лога: у стены — имя WallType, иначе — имя типа/семейства.
    public static string TypeName(Element? element)
    {
        if (element is null)
        {
            return "?";
        }

        try
        {
            if (element.Document.GetElement(element.GetTypeId()) is Element type)
            {
                return type.Name;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
        }

        return element.Name;
    }
    // Витраж не отдаёт Wall.Width.
    public static bool IsCurtain(Wall wall) =>
        wall.WallType?.Kind == WallKind.Curtain;

    // Составная — раньше порогов утеплителя: её Wall.Width API не гарантирует.
    private static (BoundaryWeight Weight, string Why) WeightFromWallType(Wall wall)
    {
        WallType? type = wall.WallType;
        if (type is null || type.Kind == WallKind.Curtain)
        {
            return (BoundaryWeight.Auxiliary, "витраж");
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool isStacked = type.Kind == WallKind.Stacked;
        CompoundStructure? structure = type.GetCompoundStructure();
        bool thin = widthMm <= DimensionThresholds.InsulationByWidthMaxMm;
        bool insulationLayers = widthMm <= DimensionThresholds.InsulationLayersByWidthMaxMm && IsInsulationOnly(structure);
        if (!isStacked && (thin || insulationLayers))
        {
            return (BoundaryWeight.Insulation, thin
                ? $"толщина {widthMm:0}≤{DimensionThresholds.InsulationByWidthMaxMm:0}мм"
                : $"толщина {widthMm:0}мм, только утеплитель");
        }

        if (widthMm > DimensionThresholds.BrickworkByWidthMaxMm)
        {
            return (BoundaryWeight.Auxiliary, $"толщина {widthMm:0}>{DimensionThresholds.BrickworkByWidthMaxMm:0}мм");
        }

        int layers = CountPhysicalLayers(structure);
        if (isStacked)
        {
            return (BoundaryWeight.Brickwork, "составная");
        }

        if (!HasStructuralMaterial(type))
        {
            return (BoundaryWeight.Brickwork, "без несущего материала");
        }

        if (layers >= BrickworkMinLayerCount)
        {
            return (BoundaryWeight.Brickwork, $"слоёв {layers}≥{BrickworkMinLayerCount}");
        }

        return (BoundaryWeight.Auxiliary, "тонкая ненесущая");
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
