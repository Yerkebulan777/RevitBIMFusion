using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

namespace ExportModule.Processors
{
    public class DwgExportProcessor(
        ILogger<DwgExportProcessor> logger,
        SheetExportService sheetExportService,
        DirectoryService directoryService) : SheetProcessorBase(logger, directoryService)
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

        protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
        {
            logger.LogInformation("Starting DWG export for {FileName}, {SheetCount} sheets", request.RevitFileName, sheets.Count);

            SheetExportBatchResult batch = sheetExportService.ExportSheets(
                sheets,
                sheet =>
                {
                    List<ElementId> sheetIds = [sheet.SheetId];
                    string safeSheetName = PathHelper.GetSafeFileName(sheet.SheetName);
                    doc.Export(exportDir, safeSheetName, sheetIds, DefaultDwgOptions);
                    return true;
                },
                request.StopOnFirstError);

            int errorsCount = batch.Errors.Count;
            long outputSizeBytes = PathHelper.EstimateDirectorySize(exportDir);

            if (batch.HasFailures)
            {
                string message = $"DWG export completed with errors. Exported {batch.SuccessCount} of {batch.TotalCount} sheets.";
                return ExportResult.Failure(batch.Errors.ToStringWithSummary(message),
                    sheetsCount: sheets.Count, errorsCount: errorsCount);
            }

            if (batch.SuccessCount > 0)
            {
                logger.LogInformation("DWG export completed, {ExportedCount} of {Total} sheets, output: {OutputFolder}",
                    batch.SuccessCount, batch.TotalCount, PathHelper.SanitizeForLog(exportDir));
                return ExportResult.Success(exportDir, TimeSpan.Zero,
                    sheetsCount: sheets.Count, outputSizeBytes: outputSizeBytes);
            }

            return ExportResult.Failure("No sheets were successfully exported to DWG",
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }
    }
}
