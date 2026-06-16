using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Core
{
    internal static class SheetLoader
    {
        public sealed record LoadResult(List<SheetModel> Sheets, string? Error)
        {
            public bool IsValid => Error is null && Sheets.Count > 0;
        }

        public static LoadResult LoadForExport(Document doc)
        {
            List<SheetModel> sheets = SheetModelHelper.GetSortedSheetModels(doc, colorEnabled: true, out _, out string errors);

            if (!string.IsNullOrEmpty(errors))
                return new LoadResult([], errors);

            if (sheets.Count == 0)
                return new LoadResult([], "No valid sheets found for export");

            return new LoadResult(sheets, null);
        }
    }
}
