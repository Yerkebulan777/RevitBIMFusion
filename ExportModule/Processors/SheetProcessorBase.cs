using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace ExportModule.Processors;

public abstract class SheetProcessorBase(ILogger logger, DirectoryService directoryService) : IExportProcessor
{
    public abstract ExportType Type { get; }
    public abstract string FileExtension { get; }
    public abstract string FolderName { get; }

    public virtual bool CanExport(UIDocument uidoc) =>
        uidoc?.Document is not null && SheetModelHelper.HasSheets(uidoc.Document);

    public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        try
        {
            string exportDir = directoryService.EnsureCreated(GetExportDirectory(request));

            SheetLoader.LoadResult loaded = SheetLoader.LoadForExport(uidoc.Document);
            return !loaded.IsValid ? ExportResult.Failure(loaded.Error!) : ExportCore(uidoc.Document, loaded.Sheets, exportDir, request);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Mirror ExportCoordinator's filter so fatal errors propagate to the
            // CLR (Revit handles those with a controlled crash) and only recoverable
            // exceptions are caught here as ExportResult.Failure.
            logger.LogError(ex, "{Type} export failed", Type);
            return ExportResult.Failure($"{Type} export exception: {ex.Message}");
        }
    }

    protected abstract string GetExportDirectory(ExportRequest request);

    protected abstract ExportResult ExportCore(
        Document doc,
        List<SheetModel> sheets,
        string exportDir,
        ExportRequest request);
}

