using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Text;
using SheetModelUtility = RevitUtils.Helpers.SheetModelHelper;

namespace ExportModule.Processors
{
    /// <summary>
    /// Процессор экспорта в DWG
    /// </summary>
    public class DwgExportProcessor(ILogger<DwgExportProcessor> logger) : IExportProcessor
    {
        public ExportType Type => ExportType.Dwg;
        public string FileExtension => ".dwg";
        public string FolderName => "02_DWG";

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

        public ExportResult Execute(UIDocument uidoc, ExportRequest request)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            try
            {
                StringBuilder errors = new();
                string exportDirectory = Path.Combine(request.BaseExportDirectory, FolderName, request.RevitFileName);
                
                _ = Directory.CreateDirectory(exportDirectory);

                // Получаем листы для экспорта
                List<RevitUtils.Models.SheetModel> sheets = SheetModelUtility.GetSortedSheetModels(
                    uidoc.Document,
                    true,
                    out _,
                    out string sheetErrors);

                _ = errors.Append(sheetErrors);

                if (errors.Length > 0)
                {
                    return ExportResult.Failure(errors.ToString());
                }

                if (sheets.Count == 0)
                {
                    return ExportResult.Failure("No valid sheets found for DWG export");
                }

                logger.LogInformation("Starting DWG export for {FileName}, {SheetCount} sheets", request.RevitFileName, sheets.Count);

                // Экспортируем каждый лист в отдельный DWG
                int exportedCount = ExportSheetsToDwg(uidoc.Document, sheets, exportDirectory, request.StopOnFirstError, errors);

                if (errors.Length > 0)
                {
                    string message = $"DWG export completed with errors. Exported {exportedCount} of {sheets.Count} sheets.";
                    _ = errors.Insert(0, message + Environment.NewLine);
                    return ExportResult.Failure(errors.ToString());
                }

                if (exportedCount > 0)
                {
                    stopwatch.Stop();
                    logger.LogInformation(
                        "DWG export completed in {Elapsed:F2}s, {ExportedCount} sheets, output folder {OutputFolder}",
                        stopwatch.Elapsed.TotalSeconds,
                        exportedCount,
                        exportDirectory);

                    if (request.OpenFolderAfterExport && Directory.Exists(exportDirectory))
                    {
                        OpenFolder(exportDirectory);
                    }

                    return ExportResult.Success(exportDirectory, stopwatch.Elapsed);
                }
                else
                {
                    return ExportResult.Failure("No sheets were successfully exported to DWG");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "DWG export failed");
                StringBuilder errors = new();
                _ = errors.AppendLine($"DWG export exception: {ex.Message}");
                return ExportResult.Failure(errors.ToString());
            }
        }

        public bool CanExport(UIDocument uidoc)
        {
            // Проверяем наличие листов
            FilteredElementCollector collector = new FilteredElementCollector(uidoc.Document).OfClass(typeof(ViewSheet));

            if (collector.FirstElement() == null)
            {
                logger.LogWarning("DWG export skipped: document contains no sheets");
                return false;
            }

            return true;
        }

        private int ExportSheetsToDwg(
            Document doc,
            List<RevitUtils.Models.SheetModel> sheets,
            string outputFolder,
            bool stopOnFirstError,
            StringBuilder errors)
        {
            int successCount = 0;

            foreach (RevitUtils.Models.SheetModel sheet in sheets)
            {
                try
                {
                    List<ElementId> sheetIds = [sheet.SheetId];

                    string safeSheetName = GetSafeFileName(sheet.SheetName);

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

        private static string GetSafeFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return "Sheet";
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            string safeName = new(fileName.Where(c => !invalidChars.Contains(c)).ToArray());

            return string.IsNullOrWhiteSpace(safeName) ? "Sheet" : safeName;
        }

        private static void OpenFolder(string folderPath)
        {
            ExplorerWindowService.OpenFolder(folderPath);
        }
    }
}
