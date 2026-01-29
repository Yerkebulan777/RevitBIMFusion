using Autodesk.Revit.DB;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    public static void SetParameterValue(Element element, string parameterKey, object? value, StorageType storage)
    {
        if (value != null)
        {
            Parameter parameter = element.LookupParameter(parameterKey);

            if (ValidateParameter(parameter, storage))
            {
                Debug.Assert(SetValue(parameter, value));
            }

        }

        throw new InvalidOperationException($"Значение для параметра {parameterKey} не может быть null");
    }

    public static void SetInstanceOrTypeParameterValue(Element element, string parameterKey, object? value, StorageType storage)
    {
        if (value != null)
        {
            Parameter? parameter = GetInstanceOrTypeParameter(element, parameterKey);

            if (parameter is null)
            {
                throw new InvalidOperationException($"Элемент не содержит параметр {parameterKey}");
            }

            if (ValidateParameter(parameter, storage))
            {
                Debug.Assert(SetValue(parameter, value));
            }

            return;
        }

        throw new InvalidOperationException($"Значение для параметра {parameterKey} не может быть null");
    }


    private static bool ValidateParameter(Parameter parameter, StorageType storageType)
    {
        if (parameter is null)
        {
            Debug.WriteLine($"Элемент не содержит параметр");
            throw new InvalidOperationException($"Элемент не содержит параметр");
        }

        if (parameter.IsReadOnly)
        {
            Debug.WriteLine($"{parameter!.Definition.Name} только для чтения");
            throw new InvalidOperationException($"{parameter!.Definition.Name} только для чтения");
        }

        if (parameter.StorageType != storageType)
        {
            Debug.WriteLine($" {parameter!.Definition.Name} имеет неверный тип {parameter.StorageType}");
            throw new InvalidOperationException($"Неверный тип {parameter!.Definition.Name}");
        }

        if (parameter.IsShared)
        {
            return parameter.ClearValue();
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
                return parameter!.Set(Convert.ToDouble(value));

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

                return parameter.Set(Convert.ToString(value));
        }

        return false;
    }

    public static Parameter? GetInstanceOrTypeParameter(Element element, string parameterName)
    {
        Parameter? parameter = element.LookupParameter(parameterName);

        if (parameter is null)
        {
            if (element is FamilyInstance familyInstance)
            {
                return familyInstance.Symbol.LookupParameter(parameterName);
            }
            else if (element is ElementType elementType)
            {
                return elementType.LookupParameter(parameterName);
            }
        }

        return parameter;
    }



}