using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class BoundaryWeightResolver
{
    private const int BrickworkMinLayerCount = 2;

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);

    // Видимость на виде сворачивается в вес Invisible (view.IsElementVisibleInView).
    // Разделитель → Invisible; не Wall (колонны, перекрытия, стены «на месте») → Auxiliary; стена — по типу.
    // Причина — коротко для лога: толщина/порог, слои, витраж, категория.
    public static (BoundaryWeight Weight, string Why) ResolveWithWhy(Element? element, View view)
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
            return element.Document.GetElement(element.GetTypeId()) is Element type ? type.Name : element.Name;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return element.Name;
        }
    }
    // Витраж не отдаёт Wall.Width.
    public static bool IsCurtain(Wall wall) =>
        wall.WallType?.Kind == WallKind.Curtain;

    // Единый фильтр всех этапов: стена не толще WallAxisMinWidthMm игнорируется. Витраж без Width не режется.
    public static bool IsThinWall(Wall wall) =>
        !IsCurtain(wall) && wall.Width <= UnitManager.MmToFoot(DimensionThresholds.WallAxisMinWidthMm);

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
        if (isStacked && widthMm >= DimensionThresholds.InsulationByWidthMaxMm)
        {
            return (BoundaryWeight.Brickwork, "составная");
        }

        if (!isStacked && widthMm <= DimensionThresholds.InsulationByWidthMaxMm)
        {
            return (BoundaryWeight.Insulation, $"толщина {widthMm:0}≤{DimensionThresholds.InsulationByWidthMaxMm:0}мм");
        }

        if (widthMm <= DimensionThresholds.BrickworkByWidthMaxMm)
        {
            (int layers, bool singleInsulation) = PhysicalLayers(structure);
            if (widthMm <= DimensionThresholds.InsulationLayersByWidthMaxMm && singleInsulation)
            {
                return (BoundaryWeight.Insulation, "прослойка");
            }

            if (layers >= BrickworkMinLayerCount)
            {
                return (BoundaryWeight.Brickwork, $"слоёв {layers}≥{BrickworkMinLayerCount}");
            }
        }

        if (widthMm > DimensionThresholds.InsulationByWidthMaxMm)
        {
            string? name = StructuralMaterialName(type);
            if (name is not null && (name.Length == 0 || ContainsIgnoreCase(name, "кладка")))
            {
                return (BoundaryWeight.Brickwork, name.Length == 0 ? "параметр пуст" : "кладка");
            }

            if (name is not null && ContainsIgnoreCase(name, "бетон"))
            {
                return (BoundaryWeight.Auxiliary, "бетон");
            }
        }

        return (BoundaryWeight.Auxiliary, "иначе");
    }

    // string.Contains(string, StringComparison) нет на net4x.
    private static bool ContainsIgnoreCase(string text, string word)
        => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.OrdinalIgnoreCase) >= 0;

    // Мембрана (толщина 0) не слой. SingleInsulation — ровно один слой, и он прослойка.
    private static (int Count, bool SingleInsulation) PhysicalLayers(CompoundStructure? structure)
    {
        if (structure is null)
        {
            return (0, false);
        }

        int count = 0;
        bool insulation = false;
        foreach (CompoundStructureLayer layer in structure.GetLayers())
        {
            if (layer.Width <= 0)
            {
                continue;
            }

            count++;
            insulation = count == 1 && layer.Function == MaterialFunctionAssignment.Insulation;
        }

        return (count, insulation);
    }

    // "" — параметр пуст. null — id есть, имя не прочитано.
    private static string? StructuralMaterialName(WallType type)
    {
        ElementId? id = type.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId();
        if (id is null || id == ElementId.InvalidElementId)
        {
            return "";
        }

        return type.Document.GetElement(id) is Material material ? material.Name ?? "" : null;
    }
}
