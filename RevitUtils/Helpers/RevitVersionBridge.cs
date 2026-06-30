using Autodesk.Revit.DB;
using System.Reflection;

namespace RevitUtils.Helpers;

/// <summary>Помощники совместимости Revit API 2019–2026 (deprecated-члены и 64-битные ElementId).</summary>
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

    /// <summary>Возвращает Id параметра сортировки, обходя deprecated SortingParameterId в Revit 2026.</summary>
    public static ElementId GetSortingParamId(BrowserOrganization org)
    {
        if (org is null)
        {
            return ElementId.InvalidElementId;
        }

        // WHY: version-stability — SortingParameterId устарел в Revit 2026, replacement GetSortingParameterIdPath.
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
                // Рефлексия не удалась — ниже fallback на legacy-свойство.
            }
        }

        return org.SortingParameterId;
    }

    /// <summary>Возвращает Id параметра группировки папки, обходя deprecated FolderItemInfo.ElementId в Revit 2026.</summary>
    public static ElementId GetGroupingParamId(FolderItemInfo info)
    {
        if (info is null)
        {
            return ElementId.InvalidElementId;
        }

        // WHY: version-stability — FolderItemInfo.ElementId устарел в Revit 2026, replacement GetGroupingParameterIdPath.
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
                // Рефлексия не удалась — ниже fallback на legacy-свойство.
            }
        }

        return info.ElementId;
    }
}
