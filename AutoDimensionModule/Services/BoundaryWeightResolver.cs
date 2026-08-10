using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Nice3point.Revit.Extensions;

namespace AutoDimensionModule.Services;

/// <summary>Вес элемента границы по двум признакам: видимость на активном виде и типовой параметр
/// «Группа модели» (в т.ч. «Колонны монолитные»). Совпадение группы — по Contains маркера, не по
/// точному равенству. Вес — единственное, что грань несёт дальше в конвейер: по нему идёт отсев
/// после merge (DimensionThresholds.MinLengthMmForWeight).</summary>
public static class BoundaryWeightResolver
{
    public const string InsulationGroup = "Утеплители";
    public const string CurtainGroup = "Витражи";
    public const string ColumnGroup = "Колонны монолитные";

    private const string ParameterName = "Группа модели";
    private const string MissingGroupLabel = "(нет)";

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
        (ColumnGroup, BoundaryWeight.Column),
    ];

    /// <summary>Вес элемента грани: скрытый на виде → Invisible, иначе — по «Группе модели»
    /// типа; группы нет или она чужая → Invisible (чужие значения копятся в
    /// <paramref name="unrecognizedGroups"/>).</summary>
    public static BoundaryWeight Resolve(
        Element? element, View view, HashSet<string>? unrecognizedGroups = null)
    {
        if (element is null || element.IsHidden(view))
        {
            return BoundaryWeight.Invisible;
        }

        string? rawGroup = GetModelGroup(element);
        if (rawGroup is null || string.IsNullOrWhiteSpace(rawGroup))
        {
            _ = unrecognizedGroups?.Add(MissingGroupLabel);
            return BoundaryWeight.Invisible;
        }

        string group = rawGroup;
        if (TryMatchWeight(group, out BoundaryWeight weight))
        {
            return weight;
        }

        _ = unrecognizedGroups?.Add(group);
        return BoundaryWeight.Invisible;
    }

    /// <summary>Значение типового параметра «Группа модели»; null — типа нет или параметра нет.</summary>
    public static string? GetModelGroup(Element element)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId == ElementId.InvalidElementId)
        {
            return null;
        }

        return element.Document.GetElement(typeId)?.FindParameter(ParameterName)?.AsString();
    }

    /// <summary>Группа содержит маркер (не точное равенство) — допуск неточных имён в модели.</summary>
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
}
