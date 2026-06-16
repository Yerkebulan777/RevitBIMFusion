using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;
using System.Text;

namespace ExportModule.Processors
{
    public class DwgExportProcessor(ILogger<DwgExportProcessor> logger) : BaseSheetExportProcessor(logger)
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

            StringBuilder errors = new();
            int exportedCount = ExportSheetsToDwg(doc, sheets, exportDir, request.StopOnFirstError, errors);

            if (errors.Length > 0)
            {
                string message = $"DWG export completed with errors. Exported {exportedCount} of {sheets.Count} sheets.";
                _ = errors.Insert(0, message + Environment.NewLine);
                return ExportResult.Failure(errors.ToString());
            }

            if (exportedCount > 0)
            {
                logger.LogInformation("DWG export completed, {ExportedCount} of {Total} sheets, output: {OutputFolder}",
                    exportedCount, sheets.Count, exportDir);
                return ExportResult.Success(exportDir, TimeSpan.Zero);
            }
            else
            {
                return ExportResult.Failure("No sheets were successfully exported to DWG");
            }
        }

        private int ExportSheetsToDwg(
            Document doc,
            List<SheetModel> sheets,
            string outputFolder,
            bool stopOnFirstError,
            StringBuilder errors)
        {
            int successCount = 0;

            foreach (SheetModel sheet in sheets)
            {
                try
                {
                    List<ElementId> sheetIds = [sheet.SheetId];
                    string safeSheetName = PathHelper.GetSafeFileName(sheet.SheetName);

                    if (doc.Export(outputFolder, safeSheetName, sheetIds, DefaultDwgOptions))
                    {
                        successCount++;

                        if (logger.IsEnabled(LogLevel.Debug))
                        {
                            logger.LogDebug("Exported sheet {SheetNumber} ({FileName}) as DWG", sheet.SheetNumber, safeSheetName);
                        }
                    }
                    else
                    {
                        _ = errors.AppendLine($"Failed to export sheet '{sheet.SheetName}': Revit API returned false.");
                        logger.LogWarning("Failed to export sheet {SheetName}: Revit API returned false", sheet.SheetName);
                        if (stopOnFirstError)
                        {
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _ = errors.AppendLine($"Failed to export sheet '{sheet.SheetName}': {ex.Message}");
                    logger.LogWarning(ex, "Failed to export sheet {SheetName}", sheet.SheetName);
                    if (stopOnFirstError)
                    {
                        break;
                    }
                }
            }

            return successCount;
        }
    }
}
