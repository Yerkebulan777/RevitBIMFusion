using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace FamilyAutoValidator.Revit;

/// <summary>Значение параметра строкой для запроса валидации (порт GetParameterStringValue / FamilyParamValueString из FamilyWrapper).</summary>
public static class FmParameterText
{
    /// <summary>Параметр элемента типа (системные типоразмеры).</summary>
    public static string? FromParameter(Document doc, Parameter parameter)
    {
        string value = parameter.AsValueString();
        if (!string.IsNullOrEmpty(value))
        {
            return value;
        }

        return parameter.StorageType switch
        {
            StorageType.Integer => parameter.AsInteger().ToString(),
            StorageType.Double => parameter.AsDouble().ToString(),
            StorageType.String => parameter.AsString(),
            StorageType.ElementId => doc.GetElement(parameter.AsElementId())?.Name ?? ElementIdHelper.GetRaw(parameter.AsElementId()).ToString(),
            _ => null,
        };
    }

    /// <summary>Параметр типоразмера внутри документа семейства.</summary>
    public static string? FromFamilyParameter(Document doc, FamilyType type, FamilyParameter parameter)
    {
        string value = type.AsValueString(parameter);
        if (!string.IsNullOrEmpty(value))
        {
            return value;
        }

        return parameter.StorageType switch
        {
            StorageType.Integer => type.AsInteger(parameter).ToString(),
            StorageType.Double => type.AsDouble(parameter).ToString(),
            StorageType.String => type.AsString(parameter),
            StorageType.ElementId => doc.GetElement(type.AsElementId(parameter))?.Name,
            _ => null,
        };
    }
}
