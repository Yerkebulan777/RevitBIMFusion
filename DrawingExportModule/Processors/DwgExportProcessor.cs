using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

using Path = System.IO.Path;

namespace DrawingExportModule.Processors;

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

        string exportDir = request.ExportDirectory;
        string failureMessage;
        try
        {
            // Revit сохраняет абсолютные ссылки на картинки: DWG должен оставаться в месте экспорта.
            File.Delete(request.DwgCompleteMarkerPath);
            SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, exportDir, request.SectionName));

            if (batch.SuccessCount == batch.TotalCount)
            {
                File.WriteAllText(request.DwgCompleteMarkerPath, string.Empty);
                logger.LogInformation("DWG done: {Total}, {Output}", batch.TotalCount, PathNormalizer.SanitizeForLog(exportDir));
                return ExportResult.Success(exportDir);
            }

            failureMessage = SheetExportService.BuildIncompleteBatchMessage(
                    new BatchFailureSpec("Сбой экспорта DWG", "экспортировано", "экспорт остановлен"),
                    batch.SuccessCount,
                    batch.TotalCount,
                    errors: batch.Errors);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "DWG export failed: {Output}", PathNormalizer.SanitizeForLog(exportDir));
            failureMessage = $"Сбой экспорта DWG: {ex.Message}";
        }

        bool cleaned = FileCleaner.TryDeleteDirectory(exportDir, logger);
        return ExportResult.Failure(failureMessage + Environment.NewLine + (cleaned
            ? "Итоговая папка DWG удалена."
            : "Не удалось полностью удалить итоговую папку DWG. Подробности в журнале."));
    }


    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, string sectionName)
    {
        List<ElementId> sheetIds = [sheet.ElementId];

        string sheetExportName = StringHelper.BuildSheetExportName(sectionName, sheet.SheetNumber, sheet.SheetName);

        string expectedFile = Path.Combine(exportDir, $"{sheetExportName}.dwg");
        File.Delete(expectedFile);

        if (!doc.Export(exportDir, sheetExportName, sheetIds, _defaultDwgOptions)
            || !FileValidator.VerifyFileWithRetry(expectedFile, logger))
        {
            logger.LogWarning("Sheet {SheetNumber}: DWG file not created: {File}", sheet.SheetNumber, PathNormalizer.SanitizeForLog(expectedFile));
            return false;
        }

        return true;
    }


}
