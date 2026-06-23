using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Processors;

public abstract class SheetProcessorBase(ILogger logger) : IExportProcessor
{
    public abstract ExportType Type { get; }

    public virtual bool CanExport(UIDocument uidoc) => SheetModelHelper.HasSheets(uidoc.Document);

    public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        _ = PathHelper.EnsureCreated(GetExportDirectory(request));

        SheetLoader.LoadResult loaded = SheetLoader.LoadForExport(uidoc.Document, logger);

        if (!loaded.IsValid)
        {
            return ExportResult.Failure(loaded.Error!);
        }

        request.IsColorEnabled = loaded.Sheets.Any(sheet => sheet.IsColorEnabled);
        return ExportCore(uidoc.Document, loaded.Sheets, request);
    }

    protected abstract string GetExportDirectory(ExportRequest request);

    protected abstract ExportResult ExportCore(Document doc, List<SheetModel> sheets, ExportRequest request);

}
