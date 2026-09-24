using Autodesk.Revit.DB;
using ElementInfoModule.Core;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ElementInfoModule.Services;

/// <summary>Читает категорию, тип, Id и основные системные параметры геометрических экземпляров.</summary>
public static class ElementInfoReader
{
    // Первый непустой — единственный уровень в строке.
    private static readonly BuiltInParameter[] _levelParameters =
    [
        BuiltInParameter.WALL_BASE_CONSTRAINT,
        BuiltInParameter.FAMILY_BASE_LEVEL_PARAM,
        BuiltInParameter.STAIRS_BASE_LEVEL_PARAM,
        BuiltInParameter.ROOF_BASE_LEVEL_PARAM,
        BuiltInParameter.FAMILY_LEVEL_PARAM,
        BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
        BuiltInParameter.SCHEDULE_LEVEL_PARAM,
        BuiltInParameter.LEVEL_PARAM,
    ];

    // Порядок слотов = порядок в строке и ключ сортировки после категории и типа.
    private static readonly BuiltInParameter[] _parameterSlots =
    [
        BuiltInParameter.ROOM_NAME,
        BuiltInParameter.ROOM_NUMBER,
        BuiltInParameter.DOOR_NUMBER,
        BuiltInParameter.ALL_MODEL_MARK,
        BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS,
        BuiltInParameter.PHASE_DEMOLISHED,
        BuiltInParameter.INSTANCE_STRUCT_USAGE_PARAM,
        BuiltInParameter.RBS_SYSTEM_NAME_PARAM,
    ];

    public static IReadOnlyList<ElementInfoRecord> Read(Document document, IEnumerable<ElementId> ids)
    {
        var typeLabels = new Dictionary<long, string>();
        var records = new List<ElementInfoRecord>();

        foreach (ElementId id in ids)
        {
            Element? element = id.ToElement<Element>(document);
            if (element is null || !IsGeometricInstance(element))
            {
                continue;
            }

            records.Add(Create(document, element, typeLabels));
        }

        return records;
    }

    private static bool IsGeometricInstance(Element element)
    {
        if (element is ElementType or View)
        {
            return false;
        }

        Category? category = element.Category;
        if (category is null || category.CategoryType != CategoryType.Model)
        {
            return false;
        }

        return element.Location is not null || element.get_BoundingBox(null) is not null;
    }

    private static ElementInfoRecord Create(Document document, Element element, Dictionary<long, string> typeLabels)
    {
        var parameters = new ElementInfoParameter[1 + _parameterSlots.Length + 1];
        parameters[0] = ReadFirst(element, _levelParameters);

        for (int i = 0; i < _parameterSlots.Length; i++)
        {
            parameters[i + 1] = Read(element, _parameterSlots[i]);
        }

        parameters[^1] = document.IsWorkshared
            ? Read(element, BuiltInParameter.ELEM_PARTITION_PARAM)
            : ElementInfoParameter.Empty;

        return new ElementInfoRecord(
            element.Category!.Name,
            TypeLabel(document, element, typeLabels),
            ElementIdHelper.GetRaw(element.Id),
            parameters);
    }

    private static string TypeLabel(Document document, Element element, Dictionary<long, string> typeLabels)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId == ElementId.InvalidElementId)
        {
            return "";
        }

        long raw = ElementIdHelper.GetRaw(typeId);
        if (typeLabels.TryGetValue(raw, out string? cached))
        {
            return cached;
        }

        string label = Label(typeId.ToElement<ElementType>(document));
        typeLabels[raw] = label;
        return label;
    }

    private static string Label(ElementType? type)
    {
        if (type is null)
        {
            return "";
        }

        string family = type.FamilyName ?? "";
        string name = type.Name ?? "";
        if (family.Length == 0 || string.Equals(family, name, StringComparison.Ordinal))
        {
            return name;
        }

        return $"{family}: {name}";
    }

    private static ElementInfoParameter ReadFirst(Element element, BuiltInParameter[] candidates)
    {
        foreach (BuiltInParameter candidate in candidates)
        {
            ElementInfoParameter parameter = Read(element, candidate);
            if (parameter.Value.Length > 0)
            {
                return parameter;
            }
        }

        return ElementInfoParameter.Empty;
    }

    private static ElementInfoParameter Read(Element element, BuiltInParameter builtIn)
    {
        Parameter? parameter = element.FindParameter(builtIn);
        if (parameter is null || !parameter.HasValue)
        {
            return ElementInfoParameter.Empty;
        }

        if (parameter.StorageType == StorageType.ElementId && parameter.AsElementId() == ElementId.InvalidElementId)
        {
            return ElementInfoParameter.Empty;
        }

        string? text = parameter.AsValueString();
        if (string.IsNullOrWhiteSpace(text) && parameter.StorageType == StorageType.String)
        {
            text = parameter.AsString();
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return ElementInfoParameter.Empty;
        }

        string name = parameter.Definition?.Name ?? "";
        return new ElementInfoParameter(name, text.Trim());
    }
}
