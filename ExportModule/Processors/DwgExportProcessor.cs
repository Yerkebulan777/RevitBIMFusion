using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

namespace ExportModule.Processors;

/// <summary>
/// DWG-экспорт. <c>ExportCore</c> — оркестрация (что делать),
/// <c>ExportSingleSheet</c> — сервисный блок (как сделать).
/// </summary>
public class DwgExportProcessor(
    ILogger<DwgExportProcessor> logger,
    SheetExportService sheetExportService,
    DirectoryService directoryService) : SheetProcessorBase(directoryService)
{
    public override ExportType Type => ExportType.Dwg;
    public override string FileExtension => ".dwg";
    public override string FolderName => "02_DWG";

    private static readonly DWGExportOptions DefaultDwgOptions = new()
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

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        logger.LogInformation("Starting DWG export for {FileName}, {SheetCount} sheets",
            request.RevitFileName, sheets.Count);

        SheetExportBatchResult batch = sheetExportService.ExportSheets(
            sheets,
            sheet => TryExportSingleSheet(doc, sheet, exportDir),
            request.StopOnFirstError);

        logger.LogInformation("DWG export completed, {ExportedCount} of {Total} sheets, output: {Output}",
            batch.SuccessCount, batch.TotalCount, PathHelper.SanitizeForLog(exportDir));

        return ExportResultBuilder.FromBatch(batch, exportDir, sheets.Count, "DWG");
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисный блок
    // ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Экспортирует один лист в DWG. Возвращает <c>true</c> если файл создан.
    /// Логирует предупреждения для диагностики.
    /// </summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir)
    {
        List<ElementId> sheetIds = [sheet.SheetId];
        string safeSheetName = PathHelper.GetSafeFileName(sheet.SheetName);
        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // doc.Export returns false on failure (no permissions, disk full,
        // Revit internal error). Previously the return value was discarded
        // with `_ = ...; return true;` — failures were silently reported
        // as success, leading to empty output directories.
        if (!doc.Export(exportDir, safeSheetName, sheetIds, DefaultDwgOptions))
        {
            logger.LogWarning("doc.Export returned false for sheet {Sheet}", sheet.SheetNumber);
            return false;
        }

        // Verify the file landed on disk — doc.Export can return true even
        // when the file is missing in some race conditions (e.g. antivirus
        // quarantine, transient I/O).
        if (!File.Exists(expectedFile))
        {
            logger.LogWarning("DWG file not found after export: {Path}", PathHelper.SanitizeForLog(expectedFile));
            return false;
        }

        return true;
    }
}
