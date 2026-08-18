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


    /// <summary>Уникальный временный каталог экспорта: {RevitFileName}-{discriminator}-{Guid} в %TEMP%.</summary>
    protected static string CreateTempDirectory(ExportRequest request, string? discriminator = null)
    {
        // WHY: уникальный каталог на запуск — иначе leftover от прошлого сбоя даёт Revit «The files already exist!».
        string prefix = discriminator is null ? request.RevitFileName : $"{request.RevitFileName}-{discriminator}";
        return DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}"));
    }

}
