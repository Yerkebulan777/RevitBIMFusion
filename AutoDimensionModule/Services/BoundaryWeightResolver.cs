using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class BoundaryWeightResolver
{
    public const string InsulationGroup = "Утеплители";
    public const string CurtainGroup = "Витражи";

    private const string ParameterName = "Группа модели";
    private const string MissingGroupLabel = "(нет)";
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);

    // Маркеры «Стены наружные» / «Стены внутренние» уже содержат «Стены» — Contains допускает
    // хвост вроде «Стены наружные несущие», когда пользователь не прописал имя группы дословно.
    private static readonly (string Marker, BoundaryWeight Weight)[] _groupRules =
    [
        (InsulationGroup, BoundaryWeight.Insulation),
        ("Стены наружные", BoundaryWeight.Wall),
        ("Стены внутренние", BoundaryWeight.Wall),
        ("Перегородки", BoundaryWeight.Wall),
        ("Отделка", BoundaryWeight.Finish),
        ("Фасады", BoundaryWeight.Finish),
        (CurtainGroup, BoundaryWeight.Auxiliary),
        ("Временные конструкции", BoundaryWeight.Auxiliary),
        ("Колонны монолитные", BoundaryWeight.Auxiliary),
    ];

    // isVisible — реальная видимость на виде (категория / фильтр / Hide / workset), не только
    // IsHidden; единственное место, где она считается для внешнего контура. Вызывающий код (2.5a)
    // кэширует её вместе с весом, чтобы не пересчитывать видимость отдельно ниже по конвейеру (шаг 3).
    // Категория раньше группы: разделитель → Invisible; не OST_Walls → Auxiliary.
    // Стена: «Группа модели», иначе толщина.
    public static BoundaryWeight Resolve(
        Element? element, View view, out bool isVisible, HashSet<string>? unrecognizedGroups = null)
    {
        if (element is null)
        {
            isVisible = false;
            return BoundaryWeight.Invisible;
        }

        if (!view.IsElementVisibleInView(element))
        {
            isVisible = false;
            return BoundaryWeight.Invisible;
        }

        isVisible = true;
        if (IsRoomSeparation(element))
        {
            return BoundaryWeight.Invisible;
        }

        if (element.Category?.Id != _wallCategoryId)
        {
            return BoundaryWeight.Auxiliary;
        }

        string group = GetModelGroup(element) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(group))
        {
            _ = unrecognizedGroups?.Add(MissingGroupLabel);
        }
        else if (TryMatchWeight(group, out BoundaryWeight weight))
        {
            return weight;
        }
        else
        {
            _ = unrecognizedGroups?.Add(group);
        }

        return element is Wall wall ? WeightFromWallThickness(wall) : BoundaryWeight.Auxiliary;
    }

    // Общая проверка реальной видимости — используется и здесь (внешний контур), и для веса дыры
    // (RoomBoundaryCollector.ResolveHoleWeight), чтобы не дублировать один и тот же вызов
    // IsElementVisibleInView в двух местах.
    public static bool IsVisible(Element? element, View view) =>
        element is not null && view.IsElementVisibleInView(element);

    public static bool IsRoomSeparation(Element? element) =>
        element?.Category?.Id == _roomSeparationCategoryId;

    public static string? GetModelGroup(Element element)
    {
        ElementId typeId = element.GetTypeId();
        return typeId == ElementId.InvalidElementId ? null : (element.Document.GetElement(typeId)?.FindParameter(ParameterName)?.AsString());
    }

    public static bool MatchesModelGroup(string? modelGroup, string marker) =>
        modelGroup?.Contains(marker) == true;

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

    // Витраж не отдаёт Wall.Width; нулевая толщина — не отделка.
    private static BoundaryWeight WeightFromWallThickness(Wall wall)
    {
        if (wall.WallType?.Kind == WallKind.Curtain)
        {
            return BoundaryWeight.Auxiliary;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        if (widthMm <= 0)
        {
            return BoundaryWeight.Auxiliary;
        }

        if (widthMm <= DimensionThresholds.FinishWallMaxWidthMm)
        {
            return BoundaryWeight.Finish;
        }

        return widthMm <= DimensionThresholds.WallByWidthMaxMm ? BoundaryWeight.Wall : BoundaryWeight.Auxiliary;
    }
}
