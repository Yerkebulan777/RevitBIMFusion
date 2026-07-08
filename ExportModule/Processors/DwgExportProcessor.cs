using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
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

        SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, request.ExportDirectory));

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
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir)
    {
        List<ElementId> sheetIds = [sheet.SheetId];
        string safeSheetName = PathNormalizer.GetSafeFileName(sheet.SheetName);
        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // Revit пишет DWG не сразу.
        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetName, sheetIds, _defaultDwgOptions),
            expectedFile,
            logger);
    }
}
