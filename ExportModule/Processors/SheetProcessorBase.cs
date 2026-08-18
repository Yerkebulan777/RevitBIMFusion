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


    protected static string CreateTempDirectory(ExportRequest request)
    {
        // WHY: уникальный каталог на запуск — leftover от прошлого сбоя не пересекается с новым прогоном
        // (PDF: Revit «The files already exist!», лог S9 ОРС04).
        return DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), $"{request.RevitFileName}-{Guid.NewGuid():N}"));
    }

}
