using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

using Path = System.IO.Path;

namespace ExportModule.Processors;

/// <summary>DWG-экспорт.</summary>
public sealed class DwgExportProcessor(ILogger<DwgExportProcessor> logger, SheetExportService sheetExportService) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Dwg;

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


    protected override ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        Document doc = uidoc.Document;
        logger.LogInformation("DWG start: {File}, {Count} sheets", request.RevitFileName, sheets.Count);

        string tempDir = DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), request.RevitFileName));

        try
        {
            SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, tempDir));

            // Инвариант: нет частичного успеха — перенос в выходную папку только при полном наборе.
            if (batch.IsFailed || batch.SuccessCount != batch.TotalCount)
            {
                string summary = batch.SuccessCount == 0
                    ? $"Сбой экспорта DWG — не экспортирован ни один лист из {batch.TotalCount} валидных."
                    : $"Сбой экспорта DWG — экспортировано {batch.SuccessCount} из {batch.TotalCount} валидных листов (перенос файлов не выполняется).";

                string message = batch.ErrorCount == 0 ? summary : summary + Environment.NewLine + batch.Errors;
                logger.LogError(
                    "DWG incomplete: {Success}/{Total}. Output move skipped.",
                    batch.SuccessCount,
                    batch.TotalCount);
                return ExportResult.Failure(message);
            }

            FileHelper.MoveFiles(tempDir, request.ExportDirectory, "*.dwg");

            logger.LogInformation("DWG done: {Total}, {Output}", batch.TotalCount, PathNormalizer.SanitizeForLog(request.ExportDirectory));
            return ExportResult.Success(request.ExportDirectory);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }


    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir)
    {
        List<ElementId> sheetIds = [sheet.SheetId];

        string safeSheetNumber = sheet.SheetNumber.GetSafeFileName();

        string expectedFile = Path.Combine(exportDir, $"{safeSheetNumber}.dwg");

        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetNumber, sheetIds, _defaultDwgOptions), expectedFile, logger);
    }


}
