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

    private const string MissingGroupLabel = "(none)";
    private static readonly ElementId _roomSeparationCategoryId = new(BuiltInCategory.OST_RoomSeparationLines);
    private static readonly ElementId _wallCategoryId = new(BuiltInCategory.OST_Walls);

    internal readonly record struct InvisibleHint(string Reason, int WidthMm, string? Group);

    // Маркеры «Стены наружные» / «Стены внутренние» уже содержат «Стены» — Contains допускает
    // хвост вроде «Стены наружные несущие», когда пользователь не прописал имя группы дословно.
    private static readonly (string Marker, BoundaryWeight Weight)[] _groupRules =
    [
        ("Утеплители", BoundaryWeight.Insulation),
        ("Стены наружные", BoundaryWeight.Wall),
        ("Стены внутренние", BoundaryWeight.Wall),
        ("Перегородки", BoundaryWeight.Wall),
        ("Отделка", BoundaryWeight.Finish),
        ("Фасады", BoundaryWeight.Finish),
        (CurtainGroup, BoundaryWeight.Auxiliary),
        ("Временные конструкции", BoundaryWeight.Auxiliary),
        ("Колонны монолитные", BoundaryWeight.Auxiliary),
    ];

    // Видимость на виде сворачивается в вес Invisible (IsVisible → IsElementVisibleInView).
    // Категория раньше группы: разделитель → Invisible; не OST_Walls → Auxiliary.
    // Стена: ALL_MODEL_MODEL («Группа модели»), иначе толщина. Нераспознанная группа → WRN в DimLog.
    public static BoundaryWeight Resolve(Element? element, View view, DimLog? log = null)
    {
        if (element is null || !IsVisible(element, view))
        {
            return BoundaryWeight.Invisible;
        }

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
            log?.UnrecognizedGroup(MissingGroupLabel);
        }
        else if (TryMatchWeight(group, out BoundaryWeight weight))
        {
            return weight;
        }
        else
        {
            log?.UnrecognizedGroup(group);
        }

        return element is Wall wall ? WeightFromWallThickness(wall) : BoundaryWeight.Auxiliary;
    }

    // Общая проверка реальной видимости — только отсюда IsElementVisibleInView:
    // Resolve (внешний контур) и вес дыры в RoomBoundaryCollector.ResolveWeight.
    public static bool IsVisible(Element? element, View view) =>
        element is not null && view.IsElementVisibleInView(element);

    public static bool IsRoomSeparation(Element? element) =>
        element?.Category?.Id == _roomSeparationCategoryId;

    public static bool IsCurtain(Wall wall, string? modelGroup = null) =>
        wall.WallType?.Kind == WallKind.Curtain
        || MatchesModelGroup(modelGroup ?? GetModelGroup(wall), CurtainGroup);

    // Почему вес Invisible: no-id / missing / sep / hidden:{hide|cat|workset|view}.
    // Для стены — толщина и «Группа модели», чтобы скрытая отделка отличалась от несущей.
    public static InvisibleHint DescribeInvisible(Element? element, ElementId elementId, View view)
    {
        if (elementId == ElementId.InvalidElementId)
        {
            return new InvisibleHint("no-id", 0, null);
        }

        if (element is null)
        {
            return new InvisibleHint("missing", 0, null);
        }

        if (IsRoomSeparation(element))
        {
            return new InvisibleHint("sep", 0, null);
        }

        int widthMm = 0;
        string? group = null;
        if (element is Wall wall && !IsCurtain(wall))
        {
            widthMm = (int)UnitManager.FootToWholeMm(wall.Width);
            group = GetModelGroup(wall);
            if (string.IsNullOrWhiteSpace(group))
            {
                group = null;
            }
        }

        return new InvisibleHint("hidden:" + HiddenHow(element, view), widthMm, group);
    }

    private static string HiddenHow(Element element, View view)
    {
        if (element.IsHidden(view))
        {
            return "hide";
        }

        Category? category = element.Category;
        if (category is not null && view.CanCategoryBeHidden(category.Id) && view.GetCategoryHidden(category.Id))
        {
            return "cat";
        }

        WorksetId worksetId = element.WorksetId;
        if (worksetId != WorksetId.InvalidWorksetId
            && view.GetWorksetVisibility(worksetId) == WorksetVisibility.Hidden)
        {
            return "workset";
        }

        return "view";
    }

    public static string? GetModelGroup(Element element) =>
        element.FindParameter(BuiltInParameter.ALL_MODEL_MODEL)?.AsString();

    public static bool MatchesModelGroup(string? modelGroup, string marker) => modelGroup?.Contains(marker) == true;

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
        if (IsCurtain(wall))
        {
            return BoundaryWeight.Auxiliary;
        }

        double widthMm = UnitManager.FootToWholeMm(wall.Width);
        return widthMm <= 0
            ? BoundaryWeight.Auxiliary
            : widthMm <= DimensionThresholds.FinishWallMaxWidthMm
            ? BoundaryWeight.Finish
            : widthMm <= DimensionThresholds.WallByWidthMaxMm ? BoundaryWeight.Wall : BoundaryWeight.Auxiliary;
    }
}
