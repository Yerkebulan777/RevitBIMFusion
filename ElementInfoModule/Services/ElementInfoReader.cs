using Autodesk.Revit.DB;
using ElementInfoModule.Core;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ElementInfoModule.Services;

/// <summary>Читает категорию, тип, Id и основные системные параметры экземпляров Model и Annotation. У линий — ещё стиль и длину.</summary>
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
        if (category is null)
        {
            return false;
        }

        if (element is not CurveElement
            && category.CategoryType is not (CategoryType.Model or CategoryType.Annotation))
        {
            return false;
        }

        return element.Location is not null || element.get_BoundingBox(null) is not null;
    }

    private static ElementInfoRecord Create(Document document, Element element, Dictionary<long, string> typeLabels)
    {
        var parameters = new List<ElementInfoParameter>(1 + _parameterSlots.Length + 3)
        {
            ReadFirst(element, _levelParameters),
        };

        for (int i = 0; i < _parameterSlots.Length; i++)
        {
            parameters.Add(Read(element, _parameterSlots[i]));
        }

        parameters.Add(document.IsWorkshared
            ? Read(element, BuiltInParameter.ELEM_PARTITION_PARAM)
            : ElementInfoParameter.Empty);

        if (element is CurveElement curve)
        {
            parameters.Add(ReadLineStyle(curve));
            parameters.Add(Read(element, BuiltInParameter.CURVE_ELEM_LENGTH));
        }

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
        string name = parameter?.Definition?.Name ?? "";
        string value = Value(parameter);
        if (name.Length == 0 || value.Length == 0)
        {
            return ElementInfoParameter.Empty;
        }

        return new ElementInfoParameter(name, value);
    }

    // WHY: AsValueString у стиля бывает пустым, хотя CurveElement.LineStyle имя уже знает.
    private static ElementInfoParameter ReadLineStyle(CurveElement curve)
    {
        Parameter? parameter = curve.FindParameter(BuiltInParameter.BUILDING_CURVE_GSTYLE);
        string name = parameter?.Definition?.Name ?? "";
        string value = Value(parameter);
        if (value.Length == 0)
        {
            value = curve.LineStyle?.Name?.Trim() ?? "";
        }

        if (name.Length == 0 || value.Length == 0)
        {
            return ElementInfoParameter.Empty;
        }

        return new ElementInfoParameter(name, value);
    }

    private static string Value(Parameter? parameter)
    {
        if (parameter is null || !parameter.HasValue)
        {
            return "";
        }

        if (parameter.StorageType == StorageType.ElementId && parameter.AsElementId() == ElementId.InvalidElementId)
        {
            return "";
        }

        string? text = parameter.AsValueString();
        if (string.IsNullOrWhiteSpace(text) && parameter.StorageType == StorageType.String)
        {
            text = parameter.AsString();
        }

        return string.IsNullOrWhiteSpace(text) ? "" : text.Trim();
    }
}
