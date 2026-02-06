using Autodesk.Revit.DB;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    public static Parameter? GetInstanceOrTypeParameter(Element element, string parameterName)
    {
        Parameter? parameter = element.LookupParameter(parameterName);

        if (parameter is null)
        {
            if (element is FamilyInstance familyInstance)
            {
                ElementId typeId = familyInstance.GetTypeId();

                if (typeId != ElementId.InvalidElementId)
                {
                    Element? elementType = familyInstance.Document.GetElement(typeId);

                    if (elementType is ElementType familyType)
                    {
                        return familyType.LookupParameter(parameterName);
                    }
                }
            }
            else if (element is ElementType elementType)
            {
                return elementType.LookupParameter(parameterName);
            }
        }

        return parameter;
    }

    public static void SetParamValue(Element element, string parameterKey, object value, StorageType storage)
    {
        Parameter? parameter = GetInstanceOrTypeParameter(element, parameterKey);

        if (ValidateParameter(parameter, storage))
        {
            if (SetValue(parameter!, value))
            {
                Debug.WriteLine($"Значение для параметра {parameter!.Definition.Name} успешно установлено");
            }
            else
            {
                Debug.WriteLine($"Не удалось установить значение для параметра {parameter!.Definition.Name}");
            }
        }
    }

    private static bool ValidateParameter(Parameter? parameter, StorageType storageType)
    {
        if (parameter is null || parameter.IsReadOnly)
        {
            return false;
        }
        else if (parameter.StorageType != storageType)
        {
            throw new InvalidOperationException($"Неверный тип {parameter.Definition.Name}");
        }

        return true;
    }

    private static bool SetValue(Parameter parameter, object value)
    {
        switch (parameter.StorageType)
        {
            case StorageType.Double:

                if (value is double doubleVal)
                {
                    return parameter.Set(doubleVal);
                }
                return parameter.Set(Convert.ToDouble(value));

            case StorageType.Integer:

                if (value is int intVal)
                {
                    return parameter.Set(intVal);
                }

                return parameter.Set(Convert.ToInt32(value));

            case StorageType.String:

                if (value is string strVal)
                {
                    return parameter.Set(strVal);
                }

                return parameter.Set(Convert.ToString(value)!);

            default:
                return false;
        }
    }



}
