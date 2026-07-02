using Autodesk.Revit.DB;
using System.Reflection;

namespace RevitUtils.Helpers;

/// <summary>Обеспечивает совместимость Revit API 2019–2026.</summary>
public static class RevitVersionBridge
{
    private static readonly PropertyInfo? ValueProperty = typeof(ElementId).GetProperty("Value");
    private static readonly PropertyInfo? IntegerValueProperty = typeof(ElementId).GetProperty("IntegerValue");

    /// <summary>Возвращает raw-значение ElementId на всех версиях API (int в net4x, long в net8).</summary>
    public static long GetRawValue(this ElementId id)
    {
        return id is null
            ? -1
            : ValueProperty is not null
            ? (long)ValueProperty.GetValue(id)
            : IntegerValueProperty is not null ? (int)IntegerValueProperty.GetValue(id) : -1;
    }

    /// <summary>Возвращает Id параметра сортировки для всех версий Revit.</summary>
    public static ElementId GetSortingParamId(BrowserOrganization org)
    {
        if (org is null)
        {
            return ElementId.InvalidElementId;
        }

        // WHY: единый API версий с новым GetSortingParameterIdPath в Revit 2026.
        MethodInfo? method = typeof(BrowserOrganization)
            .GetMethod("GetSortingParameterIdPath", BindingFlags.Public | BindingFlags.Instance);

        if (method is not null)
        {
            try
            {
                object? result = method.Invoke(org, null);

                if (result is IList<ElementId> path && path.Count > 0)
                {
                    // Последний ElementId — leaf-параметр сортировки; предыдущие — hops по ссылкам.
                    return path[path.Count - 1];
                }

                if (result is ElementId singleId)
                {
                    return singleId;
                }
            }
            catch (TargetInvocationException)
            {
                // При ошибке рефлексии используется устаревшее свойство.
            }
        }

        return org.SortingParameterId;
    }

    /// <summary>Возвращает Id параметра группировки для всех версий Revit.</summary>
    public static ElementId GetGroupingParamId(FolderItemInfo info)
    {
        if (info is null)
        {
            return ElementId.InvalidElementId;
        }

        // WHY: единый API версий с новым GetGroupingParameterIdPath в Revit 2026.
        MethodInfo? method = typeof(FolderItemInfo)
            .GetMethod("GetGroupingParameterIdPath", BindingFlags.Public | BindingFlags.Instance);

        if (method is not null)
        {
            try
            {
                object? result = method.Invoke(info, null);

                if (result is IList<ElementId> path && path.Count > 0)
                {
                    return path[path.Count - 1];
                }

                if (result is ElementId singleId)
                {
                    return singleId;
                }
            }
            catch (TargetInvocationException)
            {
                // При ошибке рефлексии используется устаревшее свойство.
            }
        }

        return info.ElementId;
    }
}
