using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Processors;

public abstract class SheetProcessorBase(DirectoryService directoryService) : IExportProcessor
{
    public abstract ExportType Type { get; }
    public abstract string FileExtension { get; }
    public abstract string FolderName { get; }

    public virtual bool CanExport(UIDocument uidoc) =>
        uidoc?.Document is not null && SheetModelHelper.HasSheets(uidoc.Document);

    public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        // Exception handling lives in ExportCoordinator — it is the single
        // orchestration point that owns the "exporter threw → ExportResult.Failure"
        // translation. Catching here too would produce double-wrapped messages
        // (e.g. "Pdf export exception: Pdf export failed: …") at the handler.
        string exportDir = directoryService.EnsureCreated(GetExportDirectory(request));

        SheetLoader.LoadResult loaded = SheetLoader.LoadForExport(uidoc.Document);
        return !loaded.IsValid ? ExportResult.Failure(loaded.Error!) : ExportCore(uidoc.Document, loaded.Sheets, exportDir, request);
    }

    protected abstract string GetExportDirectory(ExportRequest request);

    protected abstract ExportResult ExportCore(
        Document doc,
        List<SheetModel> sheets,
        string exportDir,
        ExportRequest request);
}

