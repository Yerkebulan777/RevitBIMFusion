using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Nice3point.Revit.Extensions;

namespace AutoDimensionModule.Services;

/// <summary>Вес элемента границы по двум признакам: видимость на активном виде и типовой параметр
/// «Группа модели»; несущие колонны опознаются по категории. Вес — единственное, что грань несёт
/// дальше в конвейер: по нему идёт отсев после merge (DimensionThresholds.MinLengthMmForWeight).</summary>
public static class BoundaryWeightResolver
{
    public const string InsulationGroup = "Утеплители";
    public const string CurtainGroup = "Витражи";

    private const string ParameterName = "Группа модели";

    private static readonly ElementId _structuralColumnCategoryId = new(BuiltInCategory.OST_StructuralColumns);

    private static readonly Dictionary<string, BoundaryWeight> _groupWeights = new()
    {
        [InsulationGroup] = BoundaryWeight.Insulation,
        ["Стены наружные"] = BoundaryWeight.Wall,
        ["Стены внутренние"] = BoundaryWeight.Wall,
        ["Перегородки"] = BoundaryWeight.Wall,
        ["Отделка"] = BoundaryWeight.Finish,
        ["Фасады"] = BoundaryWeight.Finish,
        [CurtainGroup] = BoundaryWeight.Auxiliary,
        ["Временные конструкции"] = BoundaryWeight.Auxiliary,
    };

    /// <summary>Вес элемента грани: скрытый на виде → Invisible, несущая колонна → Column,
    /// иначе — по «Группе модели»; группы нет или она чужая → Invisible.</summary>
    public static BoundaryWeight Resolve(Element? element, View view)
    {
        if (element is null || element.IsHidden(view))
        {
            return BoundaryWeight.Invisible;
        }

        if (element.Category?.Id == _structuralColumnCategoryId)
        {
            return BoundaryWeight.Column;
        }

        return GetModelGroup(element) is string group && _groupWeights.TryGetValue(group, out BoundaryWeight weight)
            ? weight
            : BoundaryWeight.Invisible;
    }

    /// <summary>Значение типового параметра «Группа модели» стены; null — не стена или параметра нет.</summary>
    public static string? GetModelGroup(Element element) =>
        (element as Wall)?.WallType?.FindParameter(ParameterName)?.AsString();
}
