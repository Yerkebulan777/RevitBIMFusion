using Autodesk.Revit.DB;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    public static void SetParameterValue(Element element, string parameterKey, object? value, StorageType storage)
    {
        if (value != null)
        {
            Parameter? parameter = element.LookupParameter(parameterKey);

            if (ValidateParameter(parameter, storage))
            {
                Debug.Assert(SetValue(parameter!, value));
            }
            return;
        }

        throw new InvalidOperationException($"Значение для параметра {parameterKey} не может быть null");
    }

    public static void SetDoubleValue(Element element, string parameterKey, double value, StorageType storage)
    {
        Parameter? parameter = GetInstanceOrTypeParameter(element, parameterKey);

        if (ValidateParameter(parameter, storage))
        {
            Debug.Assert(SetValue(parameter!, value));
        }

        return;
    }


    public static void SetIntegerValue(Element element, string parameterKey, int value, StorageType storage)
    {
        Parameter? parameter = GetInstanceOrTypeParameter(element, parameterKey);

        if (ValidateParameter(parameter, storage))
        {
            Debug.Assert(SetValue(parameter!, value));
        }

        return;
    }


    private static bool ValidateParameter(Parameter? parameter, StorageType storageType)
    {
        if (parameter is null)
        {
            throw new ArgumentNullException(nameof(parameter));
        }

        if (parameter.StorageType != storageType)
        {
            Debug.WriteLine($"Неверный тип {parameter.Definition.Name}");
            throw new InvalidOperationException($"Неверный тип {parameter.Definition.Name}");
        }

        return !parameter.IsReadOnly;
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
