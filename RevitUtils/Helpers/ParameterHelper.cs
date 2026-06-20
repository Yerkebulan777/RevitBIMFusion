using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    /// <summary>Возвращает параметр по имени с поиском в экземпляре и типе.</summary>
    public static Parameter? GetInstanceOrTypeParameter(Element element, string parameterName) => element.FindParameter(parameterName);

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
        // ponytail: direct type match only — Convert fallback hides type bugs.
        return parameter.StorageType switch
        {
            StorageType.Double => value is double doubleVal && parameter.Set(doubleVal),
            StorageType.Integer => value is int intVal && parameter.Set(intVal),
            StorageType.String => value is string strVal && parameter.Set(strVal),
            _ => false,
        };
    }



}
