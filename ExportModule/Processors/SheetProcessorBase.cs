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
        string exportDirectory = DirectoryLocator.EnsureCreated(request.ExportDirectory);
        logger.LogInformation("Exporting sheets to {ExportDirectory}", exportDirectory);

        List<SheetModel> sheets = [.. SheetModelHelper.GetSheetModels(uidoc.Document)];

        return sheets.Count == 0
            ? ExportResult.Failure("No valid sheets found")
            : ExportCore(uidoc.Document, sheets, request);
    }

    protected abstract ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request);



}
