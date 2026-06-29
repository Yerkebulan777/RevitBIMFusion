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
        string exportDirectory = GetExportDirectory(request);
        _ = DirectoryLocator.EnsureCreated(exportDirectory);

        request = request with { IsColorEnabled = SectionColorResolver.IsColorEnabled(exportDirectory) };

        logger.LogInformation("Exporting sheets to {ExportDirectory}", exportDirectory);

        List<SheetModel> sheets = [.. SheetModelHelper.GetSheetModels(uidoc.Document)];

        if (sheets.Count == 0)
        {
            return ExportResult.Failure("No valid sheets found for export");
        }

        return ExportCore(uidoc.Document, sheets, request, exportDirectory);
    }

    protected abstract string GetExportDirectory(ExportRequest request);

    protected abstract ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request, string exportDirectory);

}
