using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class BoundaryWeightResolver
{
    public const string CurtainGroup = "Витражи";

    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);

    // Маркеры «Стены наружные» / «Стены внутренние» уже содержат «Стены» — Contains допускает
    // хвост вроде «Стены наружные несущие», когда пользователь не прописал имя группы дословно.
    private static readonly (string Marker, BoundaryWeight Weight)[] _groupRules =
    [
        ("Утеплители", BoundaryWeight.Insulation),
        ("Стены наружные", BoundaryWeight.Brickwork),
        ("Стены внутренние", BoundaryWeight.Brickwork),
        ("Перегородки", BoundaryWeight.Brickwork),
        ("Отделка", BoundaryWeight.Brickwork),
        ("Фасады", BoundaryWeight.Brickwork),
        (CurtainGroup, BoundaryWeight.Auxiliary),
        ("Временные конструкции", BoundaryWeight.Auxiliary),
        ("Колонны монолитные", BoundaryWeight.Auxiliary),
    ];

    // Видимость на виде сворачивается в вес Invisible (view.IsElementVisibleInView).
    // Категория раньше группы: разделитель → Invisible; не OST_Walls → Auxiliary.
    // Стена: ALL_MODEL_MODEL («Группа модели»), иначе толщина.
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

        if (element.Category?.Id != _wallCategoryId)
        {
            return BoundaryWeight.Auxiliary;
        }

        string group = GetModelGroup(element) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(group) && TryMatchWeight(group, out BoundaryWeight weight)
            ? weight
            : element is Wall wall ? WeightFromWallThickness(wall) : BoundaryWeight.Auxiliary;
    }

    public static bool IsCurtain(Wall wall, string? modelGroup = null) =>
        wall.WallType?.Kind == WallKind.Curtain
        || (modelGroup ?? GetModelGroup(wall))?.Contains(CurtainGroup) == true;

    public static string? GetModelGroup(Element element) =>
        element.get_Parameter(BuiltInParameter.ALL_MODEL_MODEL)?.AsString();

    private static bool TryMatchWeight(string group, out BoundaryWeight weight)
    {
        foreach ((string marker, BoundaryWeight ruleWeight) in _groupRules)
        {
            if (group.Contains(marker))
            {
                weight = ruleWeight;
                return true;
            }
        }

        weight = default;
        return false;
    }

    // Витраж не отдаёт Wall.Width; нулевая толщина — Auxiliary.
    private static BoundaryWeight WeightFromWallThickness(Wall wall)
    {
        if (IsCurtain(wall))
        {
            return BoundaryWeight.Auxiliary;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        if (widthMm <= 0)
        {
            return BoundaryWeight.Auxiliary;
        }

        if (widthMm <= DimensionThresholds.InsulationByWidthMaxMm)
        {
            return BoundaryWeight.Insulation;
        }

        return widthMm <= DimensionThresholds.BrickworkByWidthMaxMm
            ? BoundaryWeight.Brickwork
            : BoundaryWeight.Auxiliary;
    }
}
