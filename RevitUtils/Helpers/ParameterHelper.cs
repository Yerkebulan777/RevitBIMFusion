using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class ParameterHelper
{
    /// <summary>Возвращает параметр по имени с поиском в экземпляре и типе.</summary>
    public static Parameter? GetParameterByName(Element element, string parameterName) => element.FindParameter(parameterName);

    public static void SetParamValue(Element element, string parameterName, object value, StorageType storage, ILogger? logger = null)
    {
        Parameter? parameter = element.FindParameter(parameterName);

        if (ValidateParameter(parameter, storage, logger) && !SetValue(parameter!, value))
        {
            logger?.LogWarning("Failed to set value for parameter '{ParamName}'", parameter!.Definition.Name);
        }
    }

    private static bool ValidateParameter(Parameter? parameter, StorageType storageType, ILogger? logger = null)
    {
        if (parameter is null)
        {
            logger?.LogWarning("Is null '{ParamName}'", parameter!.Definition.Name);
            return false;
        }
        else if (parameter.IsReadOnly)
        {
            logger?.LogWarning("IsReadOnly parameter '{ParamName}'", parameter!.Definition.Name);
            return false;
        }
        else if (parameter.StorageType != storageType)
        {
            logger?.LogWarning("Is {StorageType} '{ParamName}'", parameter.StorageType, parameter!.Definition.Name);
            return false;
        }

        return true;
    }

    private static bool SetValue(Parameter parameter, object value)
    {
        return parameter.StorageType switch
        {
            StorageType.Integer => value is int intVal && parameter.Set(intVal),
            StorageType.String => value is string strVal && parameter.Set(strVal),
            StorageType.Double => value is double doubleVal && parameter.Set(doubleVal),
            _ => false,
        };
    }



}
