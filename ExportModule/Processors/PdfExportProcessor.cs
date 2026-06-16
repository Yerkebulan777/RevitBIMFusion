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
    // PDFExportOptions как класс (с Combine/FileName/ColorDepth/HideUnreferencedViewTags/...)
    // добавлен в Revit 2022. В Revit 2019 PDF-экспорт использует другие enum-флаги.
    // В R19 этот процессор недоступен — координатор регистрирует его условно.
#if !REVIT2019
    /// <summary>
    /// Процессор экспорта в PDF
    /// </summary>
    public class PdfExportProcessor(ILogger<PdfExportProcessor> logger) : IExportProcessor
    {
        public ExportType Type => ExportType.Pdf;
        public string FileExtension => ".pdf";
        public string FolderName => "03_PDF";

        public ExportResult Execute(UIDocument uidoc, ExportRequest request)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();

            try
            {
                StringBuilder errors = new();
                string exportDirectory = Path.Combine(request.BaseExportDirectory, FolderName);
                _ = Directory.CreateDirectory(exportDirectory);

                string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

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
                    return ExportResult.Failure("No valid sheets found for PDF export");
                }

                logger.LogInformation("Starting PDF export for {FileName}, {SheetCount} sheets", request.RevitFileName, sheets.Count);

                // Создаем PDF опции
                PDFExportOptions pdfOptions = CreatePDFOptions(request.RevitFileName,
                    request.UseColorForPdf ? ColorDepthType.Color : ColorDepthType.GrayScale);

                // Выполняем экспорт
                List<ElementId> sheetIds = new(sheets.Count);
                foreach (RevitUtils.Models.SheetModel sheet in sheets)
                {
                    sheetIds.Add(sheet.SheetId);
                }

                bool success = uidoc.Document.Export(exportDirectory, sheetIds, pdfOptions);

                stopwatch.Stop();

                if (success)
                {
                    logger.LogInformation("PDF export completed in {Elapsed:F2}s", stopwatch.Elapsed.TotalSeconds);

                    if (request.OpenFolderAfterExport && File.Exists(outputFilePath))
                    {
                        OpenFolder(exportDirectory);
                    }

                    return ExportResult.Success(outputFilePath, stopwatch.Elapsed);
                }
                else
                {
                    _ = errors.AppendLine("PDF export failed: Revit API returned false.");
                    logger.LogError("PDF export failed - unknown error");
                    return ExportResult.Failure(errors.ToString());
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                logger.LogError(ex, "PDF export failed");
                StringBuilder errors = new();
                _ = errors.AppendLine($"PDF export exception: {ex.Message}");
                return ExportResult.Failure(errors.ToString());
            }
        }

        public bool CanExport(UIDocument uidoc)
        {
            if (uidoc?.Document == null)
            {
                logger.LogWarning("PDF export skipped: active document is not available");
                return false;
            }

            // Проверяем наличие листов
            FilteredElementCollector collector = new FilteredElementCollector(uidoc.Document)
                .OfClass(typeof(ViewSheet));

            if (collector.FirstElement() == null)
            {
                logger.LogWarning("PDF export skipped: document contains no sheets");
                return false;
            }

            return true;
        }

        private static PDFExportOptions CreatePDFOptions(string fileName, ColorDepthType colorType)
        {
            return new PDFExportOptions
            {
                Combine = true,
                StopOnError = true,
                FileName = fileName,
                ColorDepth = colorType,
                PaperFormat = ExportPaperFormat.Default,
                RasterQuality = RasterQualityType.Medium,
                ExportQuality = PDFExportQualityType.DPI300,
                HideUnreferencedViewTags = true,
                HideCropBoundaries = true,
                HideReferencePlane = true,
                ZoomType = ZoomType.Zoom,
                HideScopeBoxes = true,
                ZoomPercentage = 100,
                AlwaysUseRaster = false,
                ReplaceHalftoneWithThinLines = false
            };
        }

        private static void OpenFolder(string folderPath)
        {
            ExplorerWindowService.OpenFolder(folderPath);
        }
    }
#endif
}
