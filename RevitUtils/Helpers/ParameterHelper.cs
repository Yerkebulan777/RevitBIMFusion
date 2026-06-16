using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    /// <summary>
    /// Gets a parameter by name, searching both the instance and the type (FamilySymbol/ElementType).
    /// Delegates to <see cref="Nice3point.Revit.Extensions.ElementExtensions.FindParameter"/>.
    /// </summary>
    public static Parameter? GetInstanceOrTypeParameter(Element element, string parameterName)
    {
        return element.FindParameter(parameterName);
    }

    public static void SetParamValue(Element element, string parameterKey, object value, StorageType storage, ILogger? logger = null)
    {
        Parameter? parameter = GetInstanceOrTypeParameter(element, parameterKey);

        if (ValidateParameter(parameter, storage))
        {
            if (SetValue(parameter!, value))
            {
                logger?.LogDebug("Parameter '{ParamName}' set successfully", parameter!.Definition.Name);
            }
            else
            {
                logger?.LogWarning("Failed to set value for parameter '{ParamName}'", parameter!.Definition.Name);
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
