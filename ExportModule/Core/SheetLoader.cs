using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Core;

internal static class SheetLoader
{
    public sealed record LoadResult(List<SheetModel> Sheets, string? Error)
    {
        public bool IsValid => Error is null && Sheets.Count > 0;
    }

    public static LoadResult LoadForExport(Document doc)
    {
        List<SheetModel> sheets = SheetModelHelper.GetSortedSheetModels(doc, colorEnabled: true, out _, out string errors);

        return !string.IsNullOrEmpty(errors)
            ? new LoadResult([], errors)
            : sheets.Count == 0 ? new LoadResult([], "No valid sheets found for export") : new LoadResult(sheets, null);
    }
}
