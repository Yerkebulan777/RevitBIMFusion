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

        // Экспорт идёт во временную папку и переносится в целевую только при 100% успехе —
        // так же, как PDF печатает во временную папку перед merge. Иначе при обрыве на середине
        // в целевой папке остаётся частичный набор DWG, и пользователь не может доверять результату.
        string tempDir = DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), $"{request.RevitFileName}-DWG"));

        try
        {
            // DWG-имя строится из имени листа после санитизации. Два листа, имена которых различаются
            // только вырезаемыми символами (`,`, `;`, `=`, завершающие точки, регистр), дают одно имя —
            // без дедупа второй молча перезапишет первый. Регистронезависимо: ФС Windows тоже такая.
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, tempDir, usedNames));

            if (batch.IsFailed)
            {
                string message = $"DWG export failed: {batch.TotalCount} sheet(s).";
                return ExportResult.Failure(batch.Errors.ToStringWithSummary(message));
            }

            MoveExportedFiles(tempDir, request.ExportDirectory);

            logger.LogInformation("DWG done: {Total}, {Output}", batch.TotalCount, PathNormalizer.SanitizeForLog(request.ExportDirectory));
            return ExportResult.Success(request.ExportDirectory);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>Переносит все DWG из временной папки в целевую — вызывается только после успеха всех листов.</summary>
    private static void MoveExportedFiles(string tempDir, string exportDir)
    {
        foreach (string file in Directory.GetFiles(tempDir, "*.dwg"))
        {
            string destination = Path.Combine(exportDir, Path.GetFileName(file));

            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(file, destination);
        }
    }

    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, HashSet<string> usedNames)
    {
        List<ElementId> sheetIds = [sheet.SheetId];

        string baseName = sheet.SheetName.GetSafeFileName();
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
