using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Core;

internal static class SheetLoader
{
    public sealed record LoadResult(List<SheetModel> Sheets, string? Error)
    {
        public bool IsValid => Error is null && Sheets.Count > 0;
    }

    public static LoadResult LoadForExport(Document doc, ILogger? logger = null)
    {
        List<SheetModel> sheets = SheetModelHelper.GetSortedSheetModels(doc, out string errors, logger);

        return !string.IsNullOrEmpty(errors)
            ? new LoadResult([], errors)
            : sheets.Count == 0 ? new LoadResult([], "No valid sheets found for export") : new LoadResult(sheets, null);
    }
}
