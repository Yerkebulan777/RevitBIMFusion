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

    internal static BoundaryWeight ResolveCached(long id, View view, Dictionary<long, BoundaryWeight> cache)
    {
        if (!cache.TryGetValue(id, out BoundaryWeight weight))
        {
            weight = ResolveWeightWithReason(view.Document.GetElement(ElementIdHelper.Create(id)), view).Weight.NormalizeUnknown();
            cache[id] = weight;
        }

        return weight;
    }

    // Вес грани: важнее из веса хоста и владельца reference — так RoomHole остаётся защищённым.
    internal static BoundaryWeight ResolveFaceCached(long hostId, Reference reference, View view, Dictionary<long, BoundaryWeight> cache)
    {
        BoundaryWeight host = ResolveCached(hostId, view, cache);
        BoundaryWeight owner = ResolveCached(ElementIdHelper.GetRaw(reference.ElementId), view, cache);
        return host <= owner ? host : owner;
    }

    public static (BoundaryWeight Weight, string Why) ResolveWeightWithReason(Element? element, View view)
    {
        // Ось Grid всегда Auxiliary, даже скрытая на виде.
        if (element is Grid)
        {
            return (BoundaryWeight.Auxiliary, "grid");
        }

        if (element is null || !view.IsElementVisibleInView(element))
        {
            return (BoundaryWeight.Invisible, "hidden in view");
        }

        if (element.Category?.Id == _roomSeparationCategoryId)
        {
            return (BoundaryWeight.Invisible, "room separator");
        }

        if (element is not Wall wall)
        {
            return (BoundaryWeight.Auxiliary, "not a wall: " + (element.Category?.Name ?? element.GetType().Name));
        }

        return ResolveWallWeight(wall);
    }

    public static string GetElementTypeName(Element? element)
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
    public static bool IsCurtain(Wall wall) =>
        wall.WallType?.Kind == WallKind.Curtain;

    public static bool IsThinWall(Wall wall) =>
        !IsCurtain(wall) && wall.Width <= UnitManager.MmToFoot(DimensionThresholds.WallAxisMinWidthMm);

    private static (BoundaryWeight Weight, string Why) ResolveWallWeight(Wall wall)
    {
        WallType? type = wall.WallType;
        if (type is null || type.Kind == WallKind.Curtain)
        {
            return (BoundaryWeight.Auxiliary, "curtain wall");
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        bool isStacked = type.Kind == WallKind.Stacked;
        CompoundStructure? structure = type.GetCompoundStructure();
        if (isStacked && widthMm >= DimensionThresholds.InsulationByWidthMaxMm)
        {
            return (BoundaryWeight.Brickwork, "stacked");
        }

        if (!isStacked && widthMm <= DimensionThresholds.InsulationByWidthMaxMm)
        {
            return (BoundaryWeight.Insulation, $"width {widthMm:0}<={DimensionThresholds.InsulationByWidthMaxMm:0} mm");
        }

        if (widthMm <= DimensionThresholds.BrickworkByWidthMaxMm)
        {
            (int layers, bool singleInsulation) = CountPhysicalLayers(structure);
            if (widthMm <= DimensionThresholds.InsulationLayersByWidthMaxMm && singleInsulation)
            {
                return (BoundaryWeight.Insulation, "interlayer");
            }

            if (layers >= BrickworkMinLayerCount)
            {
                return (BoundaryWeight.Brickwork, $"layers {layers}>={BrickworkMinLayerCount}");
            }
        }

        if (widthMm > DimensionThresholds.InsulationByWidthMaxMm)
        {
            string? name = GetStructuralMaterialName(type);
            if (name is not null && (name.Length == 0 || ContainsIgnoreCase(name, "кладка")))
            {
                return (BoundaryWeight.Brickwork, name.Length == 0 ? "empty parameter" : "brickwork");
            }

            if (name is not null && ContainsIgnoreCase(name, "бетон"))
            {
                return (BoundaryWeight.Auxiliary, "concrete");
            }
        }

        return (BoundaryWeight.Auxiliary, "otherwise");
    }

    private static bool ContainsIgnoreCase(string text, string word)
        => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.OrdinalIgnoreCase) >= 0;

    private static (int Count, bool SingleInsulation) CountPhysicalLayers(CompoundStructure? structure)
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

    private static string? GetStructuralMaterialName(WallType type)
    {
        ElementId? id = type.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId();
        if (id is null || id == ElementId.InvalidElementId)
        {
            return "";
        }

        return type.Document.GetElement(id) is Material material ? material.Name ?? "" : null;
    }
}
