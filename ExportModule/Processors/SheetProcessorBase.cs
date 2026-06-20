using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Processors;

public abstract class SheetProcessorBase(DirectoryService directoryService, ILogger logger) : IExportProcessor
{
    public abstract ExportType Type { get; }
    public abstract string FileExtension { get; }
    public abstract string FolderName { get; }

    public virtual bool CanExport(UIDocument uidoc) => SheetModelHelper.HasSheets(uidoc.Document);

    public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        directoryService.EnsureCreated(GetExportDirectory(request));

        SheetLoader.LoadResult loaded = SheetLoader.LoadForExport(uidoc.Document, logger);

        return !loaded.IsValid ? ExportResult.Failure(loaded.Error!) : ExportCore(uidoc.Document, loaded.Sheets, request);
    }

    protected abstract string GetExportDirectory(ExportRequest request);

    protected abstract ExportResult ExportCore(Document doc, List<SheetModel> sheets, ExportRequest request);

}
