using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

using Path = System.IO.Path;

namespace ExportModule.Processors;

/// <summary>DWG-экспорт: оркестрация в ExportCore, сервисный блок в TryExportSingleSheet.</summary>
public class DwgExportProcessor(ILogger<DwgExportProcessor> logger, SheetExportService sheetExportService) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Dwg;
    private const string FolderName = "02_DWG";

    private static readonly DWGExportOptions _defaultDwgOptions = new()
    {
        ACAPreference = ACAObjectPreference.Geometry,
        Colors = ExportColorMode.TrueColorPerView,
        PropOverrides = PropOverrideMode.ByEntity,
        ExportOfSolids = SolidGeometry.ACIS,
        TextTreatment = TextTreatment.Exact,
        TargetUnit = ExportUnit.Millimeter,
        FileVersion = ACADVersion.R2007,
        PreserveCoincidentLines = true,
        HideUnreferenceViewTags = true,
        HideReferencePlane = true,
        SharedCoords = true,
        HideScopeBox = true,
        MergedViews = true,
    };

    protected override string GetExportDirectory(ExportRequest request) =>
        Path.Combine(request.BaseExportDirectory, FolderName, request.RevitFileName);

    // ────────────────────────────────────────────────────────────────────
    //  Оркестрация
    // ────────────────────────────────────────────────────────────────────

    protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request, string exportDirectory)
    {
        logger.LogInformation("Starting DWG export: file={File}, sheets={Count}", request.RevitFileName, sheets.Count);

        SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, exportDirectory), request.StopOnFirstError);

        logger.LogInformation("DWG export done: {Exported}/{Total} sheets, output={Output}", batch.SuccessCount, batch.TotalCount, PathNormalizer.SanitizeForLog(exportDirectory));

        if (batch.Errors.HasErrors)
        {
            string message = $"DWG completed with errors. Exported {batch.SuccessCount} of {batch.TotalCount} sheets.";
            return ExportResult.Failure(batch.Errors.ToStringWithSummary(message));
        }

        return batch.SuccessCount > 0
            ? ExportResult.Success(exportDirectory)
            : ExportResult.Failure("No sheets were successfully exported to DWG");
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисный блок
    // ────────────────────────────────────────────────────────────────────

    /// <summary>Экспортирует один лист в DWG. Возвращает true, если файл создан.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir)
    {
        List<ElementId> sheetIds = [sheet.SheetId];
        string safeSheetName = PathNormalizer.GetSafeFileName(sheet.SheetName);
        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // Bounded retry даёт Revit время записать DWG на диск.
        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetName, sheetIds, _defaultDwgOptions),
            expectedFile,
            logger);
    }


}
