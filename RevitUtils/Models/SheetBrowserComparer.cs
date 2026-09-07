using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace RevitUtils.Models;

public sealed class SheetBrowserComparer(BrowserOrganization org)
{
    private readonly BrowserOrganization _org = org;
    private readonly ElementId _sortingParamId = GetSortingParamId(org);

    internal bool Descending { get; } = org.SortingOrder == SortingOrder.Descending;

    internal SheetBrowserSortKey KeyFor(ViewSheet sheet, IReadOnlyList<string> folderPath)
    {
        Parameter? param = _sortingParamId is null || _sortingParamId == ElementId.InvalidElementId
            ? null
            : FindSortingParameter(sheet, _sortingParamId);

        if (param is null || !param.HasValue)
        {
            return SheetBrowserSortKey.FromText(folderPath, sheet.SheetNumber);
        }

        string leaf = param.StorageType == StorageType.ElementId
            ? param.AsElementId().ToElement(_org.Document)?.Name ?? string.Empty
            : param.AsValueString() ?? param.AsString() ?? sheet.SheetNumber;

        return SheetBrowserSortKey.FromText(folderPath, leaf);
    }

    private static ElementId GetSortingParamId(BrowserOrganization org)
    {
#if REVIT2026
        // WHY: SortingParameterId устарел в R2026 — leaf из GetSortingParameterIdPath.
        IList<ElementId> path = org.GetSortingParameterIdPath();
        return path.Count > 0 ? path[path.Count - 1] : ElementId.InvalidElementId;
#else
        return org.SortingParameterId;
#endif
    }

    private static Parameter? FindSortingParameter(ViewSheet sheet, ElementId paramId)
    {
        long rawId = ElementIdHelper.GetRaw(paramId);

        // WHY: BuiltInParameter — отрицательный raw; shared/project — положительный ElementId, get_Parameter(ElementId) нет в API.
        if (rawId < 0)
        {
            return sheet.get_Parameter((BuiltInParameter)(int)rawId);
        }

        foreach (Parameter parameter in sheet.GetOrderedParameters())
        {
            if (parameter.Id == paramId)
            {
                return parameter;
            }
        }

        return null;
    }
}
