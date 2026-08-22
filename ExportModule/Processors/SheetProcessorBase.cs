using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Processors;

public abstract class SheetProcessorBase(ILogger logger) : IExportProcessor
{
    public abstract ExportType Type { get; }

    public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        string exportDirectory = DirectoryLocator.EnsureCreated(request.ExportDirectory);
        logger.LogInformation("Exporting sheets to {ExportDirectory}", exportDirectory);

        List<SheetModel> sheets = [.. SheetModelHelper.GetSheetModels(uidoc.Document)];

        return sheets.Count == 0
            ? ExportResult.Failure("No valid sheets found")
            : ExportCore(uidoc, sheets, request);
    }

    protected abstract ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request);

}
