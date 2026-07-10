using Autodesk.Revit.DB;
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

    protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        logger.LogInformation("DWG start: {File}, {Count} sheets", request.RevitFileName, sheets.Count);

        // DWG-имя строится из имени листа после санитизации. Два листа, имена которых различаются
        // только вырезаемыми символами (`,`, `;`, `=`, завершающие точки, регистр), дают одно имя —
        // без дедупа второй молча перезапишет первый. Регистронезависимо: ФС Windows тоже такая.
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, request.ExportDirectory, usedNames));

        logger.LogInformation("DWG done: {Exported}/{Total}, {Output}", batch.SuccessCount, batch.TotalCount, PathNormalizer.SanitizeForLog(request.ExportDirectory));

        if (batch.Errors.HasErrors)
        {
            string message = $"DWG errors: exported {batch.SuccessCount}/{batch.TotalCount}.";
            return ExportResult.Failure(batch.Errors.ToStringWithSummary(message));
        }

        return batch.SuccessCount > 0
            ? ExportResult.Success(request.ExportDirectory)
            : ExportResult.Failure("No DWG sheets exported");
    }

    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, HashSet<string> usedNames)
    {
        List<ElementId> sheetIds = [sheet.SheetId];

        // fallback "Sheet" исключает файл ".dwg" без имени, если имя листа целиком вырезалось.
        string baseName = sheet.SheetName.GetSafeFileName(fallback: "Sheet");
        string safeSheetName = EnsureUniqueDwgName(baseName, usedNames);

        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // Revit пишет DWG не сразу.
        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetName, sheetIds, _defaultDwgOptions), expectedFile, logger);
    }

    /// <summary>Гарантирует уникальность DWG-имени в пределах прогона: при коллизии добавляет _2, _3, … .</summary>
    private static string EnsureUniqueDwgName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName))
        {
            return baseName;
        }

        int suffix = 2;
        string candidate;
        do
        {
            candidate = $"{baseName}_{suffix++}";
        }
        while (!usedNames.Add(candidate));

        return candidate;
    }



}
