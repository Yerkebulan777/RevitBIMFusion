using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace RevitUtils.Models;

/// <summary>Сравнивает листы по правилам группировки и сортировки Project Browser (папки → параметр → номер → имя).
/// Ключи сортировки читаются из Revit API один раз на лист в конструкторе; Compare сравнивает только
/// закэшированные строки, без обращений к API на каждую пару.</summary>
public sealed class SheetBrowserComparer : IComparer<ViewSheet>
{
    private readonly Document _doc;
    private readonly Dictionary<ElementId, string[]> _sortKeysBySheetId;

    public SheetBrowserComparer(BrowserOrganization org, IEnumerable<ViewSheet> sheets)
    {
        _doc = org.Document;

        IList<FolderOptions> folderOptions = org.GetFolderOptions();
        ElementId sortingParamId = GetSortingParamId(org);

        _sortKeysBySheetId = [];
        foreach (ViewSheet sheet in sheets)
        {
            _sortKeysBySheetId[sheet.Id] = BuildSortKey(sheet, folderOptions, sortingParamId);
        }
    }

    /// <summary>Возвращает raw-значение ElementId на всех версиях API (int в net4x до 2023, long с 2024).</summary>
    private static long GetRawValue(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id?.Value ?? -1;
#else
        id?.IntegerValue ?? -1;
#endif

    /// <summary>Возвращает Id параметра сортировки для всех версий Revit.</summary>
    private static ElementId GetSortingParamId(BrowserOrganization org)
    {
#if REVIT2026
        IList<ElementId> path = org.GetSortingParameterIdPath();
        return path.Count > 0 ? path[path.Count - 1] : ElementId.InvalidElementId;
#else
        return org.SortingParameterId;
#endif
    }

    /// <summary>Иерархическое сравнение двух листов по закэшированным ключам (папки, параметр сортировки, номер, имя).</summary>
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

        string[] keysX = _sortKeysBySheetId[x.Id];
        string[] keysY = _sortKeysBySheetId[y.Id];

        for (int i = 0; i < keysX.Length; i++)
        {
            int cmp = string.Compare(keysX[i], keysY[i], StringComparison.OrdinalIgnoreCase);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return 0;
    }

    /// <summary>Строит ключ сортировки листа: [папки группировки..., параметр сортировки, номер листа, имя листа].</summary>
    private string[] BuildSortKey(ViewSheet sheet, IList<FolderOptions> folderOptions, ElementId sortingParamId)
    {
        string[] keys = new string[folderOptions.Count + 3];
        int i = 0;

        foreach (FolderOptions option in folderOptions)
        {
            keys[i++] = GetParamValueString(sheet, option.ParameterId);
        }

        keys[i++] = sortingParamId != ElementId.InvalidElementId ? GetParamValueString(sheet, sortingParamId) : string.Empty;
        keys[i++] = sheet.SheetNumber ?? string.Empty;
        keys[i] = sheet.Name ?? string.Empty;

        return keys;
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
