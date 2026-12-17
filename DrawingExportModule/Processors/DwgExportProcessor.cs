using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

using Path = System.IO.Path;

namespace DrawingExportModule.Processors;

public sealed class DwgExportProcessor(ILogger<DwgExportProcessor> logger, SheetExportService sheetExportService) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Dwg;

    // Маркер fresh-skip прежних версий: больше не пишется, остатки в старых папках — мусор.
    private const string LegacyDwgCompleteMarker = ".rbf-dwg-export-complete";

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
            // Старые DWG (переименованные/удалённые листы) не должны остаться в итоговой папке; не удалился — бросит, экспорт упадёт.
            foreach (string stale in Directory.GetFiles(exportDir, ExportRequest.DwgSearchPattern))
            {
                File.Delete(stale);
            }

            // Занятый маркер экспорту не помеха, поэтому удаление best-effort.
            FileCleaner.DeleteExistsFile(Path.Combine(exportDir, LegacyDwgCompleteMarker), logger, LogLevel.Information);

            SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, exportDir, request.SectionName));

            if (batch.SuccessCount == batch.TotalCount)
            {
                logger.LogInformation("DWG done: {Total}, {Output}", batch.TotalCount, PathNormalizer.SanitizeForLog(exportDir));
                return ExportResult.Success(exportDir);
            }

            failureMessage = SheetExportService.BuildIncompleteBatchMessage(
                    new BatchFailureSpec("Сбой экспорта DWG", "экспортировано", "экспорт остановлен"),
                    batch.SuccessCount,
                    batch.TotalCount,
                    error: batch.Error);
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


    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, string sectionName)
    {
        List<ElementId> sheetIds = [sheet.ElementId];

        string section = doc.GetElement(sheet.ElementId) is ViewSheet viewSheet ? viewSheet.ResolveSection(sectionName) : sectionName;
        string sheetExportName = StringHelper.BuildSheetExportName(section, sheet.SheetNumber, sheet.SheetName);

        string expectedFile = Path.Combine(exportDir, $"{sheetExportName}.dwg");
        // Папка уже очищена; нужно только когда два листа дают одно имя экспорта — второй перезаписывает первый.
        File.Delete(expectedFile);

        logger.LogInformation("Sheet {SheetNumber}: DWG export started", sheet.SheetNumber);
        if (!doc.Export(exportDir, sheetExportName, sheetIds, _defaultDwgOptions))
        {
            logger.LogWarning("Sheet {SheetNumber}: Document.Export returned false", sheet.SheetNumber);
            return false;
        }

        if (!FileValidator.VerifyFileWithRetry(expectedFile, logger))
        {
            logger.LogWarning("Sheet {SheetNumber}: DWG file not ready after verification: {File}", sheet.SheetNumber, PathNormalizer.SanitizeForLog(expectedFile));
            return false;
        }

        logger.LogInformation("Sheet {SheetNumber}: DWG export completed", sheet.SheetNumber);
        return true;
    }


}
