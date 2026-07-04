using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using System.Reflection;

namespace RevitUtils.Models;

/// <summary>Сравнивает листы по правилам группировки и сортировки Project Browser (папки → параметр → номер → имя).</summary>
public sealed class SheetBrowserComparer : IComparer<ViewSheet>
{
    private readonly Document _doc;
    private readonly IList<FolderOptions> _folderOptions;
    private readonly ElementId _sortingParamId;

    private static readonly PropertyInfo? ValueProperty = typeof(ElementId).GetProperty("Value");
    private static readonly PropertyInfo? IntegerValueProperty = typeof(ElementId).GetProperty("IntegerValue");

    public SheetBrowserComparer(BrowserOrganization org)
    {
        _doc = org.Document;
        _sortingParamId = GetSortingParamId(org);
        _folderOptions = org.GetFolderOptions();
    }

    /// <summary>Возвращает raw-значение ElementId на всех версиях API (int в net4x, long в net8).</summary>
    private static long GetRawValue(ElementId id)
    {
        return id is null
            ? -1
            : ValueProperty is not null
            ? (long)ValueProperty.GetValue(id)
            : IntegerValueProperty is not null ? (int)IntegerValueProperty.GetValue(id) : -1;
    }

    /// <summary>Возвращает Id параметра сортировки для всех версий Revit.</summary>
    private static ElementId GetSortingParamId(BrowserOrganization org)
    {
        if (org is null)
        {
            return ElementId.InvalidElementId;
        }

        MethodInfo? method = typeof(BrowserOrganization)
            .GetMethod("GetSortingParameterIdPath", BindingFlags.Public | BindingFlags.Instance);

        if (method is not null)
        {
            try
            {
                object? result = method.Invoke(org, null);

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
            }
        }

        return org.SortingParameterId;
    }

    /// <summary>Иерархическое сравнение двух листов по активным правилам обозревателя проекта.</summary>
    public int Compare(ViewSheet? x, ViewSheet? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        // 1. Правила группировки (папки)
        foreach (FolderOptions option in _folderOptions)
        {
            int cmp = string.Compare(GetParamValueString(x, option.ParameterId),
                GetParamValueString(y, option.ParameterId), StringComparison.OrdinalIgnoreCase);

            if (cmp != 0)
            {
                return cmp;
            }
        }

        // 2. Основной параметр сортировки
        if (_sortingParamId != ElementId.InvalidElementId)
        {
            int cmp = string.Compare(GetParamValueString(x, _sortingParamId),
                GetParamValueString(y, _sortingParamId), StringComparison.OrdinalIgnoreCase);

            if (cmp != 0)
            {
                return cmp;
            }
        }

        // 3. Резервная сортировка по номеру листа
        int sheetNumberCmp = string.Compare(x.SheetNumber, y.SheetNumber, StringComparison.OrdinalIgnoreCase);
        if (sheetNumberCmp != 0)
        {
            return sheetNumberCmp;
        }

        // 4. Резервная сортировка по имени листа
        return string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
    }

    private string GetParamValueString(ViewSheet sheet, ElementId paramId)
    {
        if (paramId is null || paramId == ElementId.InvalidElementId)
        {
            return string.Empty;
        }

        long rawId = GetRawValue(paramId);

        // BuiltInParameter кодируется отрицательным raw-значением; у shared/project-параметров — положительный ElementId.
        // get_Parameter(ElementId) отсутствует в нативном API — shared-параметры ищем перебором по Id.
        Parameter? param = rawId < 0 ? sheet.get_Parameter((BuiltInParameter)(int)rawId) : FindParameterById(sheet, paramId);

        return param is null || !param.HasValue
            ? string.Empty
            : param.StorageType switch
            {
                StorageType.String => param.AsString() ?? string.Empty,
                StorageType.Integer => param.AsValueString() ?? param.AsInteger().ToString(),
                StorageType.Double => param.AsValueString() ?? param.AsDouble().ToString("F6"),
                StorageType.ElementId => GetReferencedElementName(param.AsElementId()),
                _ => string.Empty,
            };
    }

    private static Parameter? FindParameterById(ViewSheet sheet, ElementId paramId)
    {
        foreach (Parameter parameter in sheet.GetOrderedParameters())
        {
            if (parameter.Id == paramId)
            {
                return parameter;
            }
        }

        return null;
    }

    private string GetReferencedElementName(ElementId refId)
    {
        if (refId == ElementId.InvalidElementId)
        {
            return string.Empty;
        }

        var refElement = refId.ToElement(_doc);

        return refElement?.Name ?? string.Empty;
    }
}
