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

        string tempDir = DirectoryLocator.CreateTempDirectory();

        try
        {
            SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, tempDir, request.SectionName));

            // Инвариант: нет частичного успеха — перенос в выходную папку только при полном наборе.
            if (batch.SuccessCount != batch.TotalCount)
            {
                return ExportResult.Failure(SheetExportService.BuildIncompleteBatchMessage(
                        new BatchFailureSpec("Сбой экспорта DWG", "экспортировано", "перенос файлов не выполняется"),
                        batch.SuccessCount,
                        batch.TotalCount,
                        errors: batch.Errors));
            }

            FileHelper.MoveFiles(tempDir, request.ExportDirectory, "*.dwg");

            logger.LogInformation("DWG done: {Total}, {Output}", batch.TotalCount, PathNormalizer.SanitizeForLog(request.ExportDirectory));
            return ExportResult.Success(request.ExportDirectory);
        }
        finally
        {
            _ = FileCleaner.TryDeleteDirectory(tempDir, logger);
        }
    }


    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, string sectionName)
    {
        List<ElementId> sheetIds = [sheet.ElementId];

        string sheetExportName = StringHelper.BuildSheetExportName(sectionName, sheet.SheetNumber, sheet.SheetName);

        string expectedFile = Path.Combine(exportDir, $"{sheetExportName}.dwg");

        if (!FileValidator.Verify(() => doc.Export(exportDir, sheetExportName, sheetIds, _defaultDwgOptions), expectedFile, logger))
        {
            logger.LogWarning("Sheet {SheetNumber}: DWG file not created: {File}", sheet.SheetNumber, PathNormalizer.SanitizeForLog(expectedFile));
            return false;
        }

        return true;
    }


}
