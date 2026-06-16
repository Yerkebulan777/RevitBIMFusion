using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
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
                string exportDirectory = Path.Combine(request.BaseExportDirectory, FolderName);
                _ = Directory.CreateDirectory(exportDirectory);

                string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

                // Получаем листы для экспорта
                List<RevitUtils.Models.SheetModel> sheets = SheetModelUtility.GetSortedSheetModels(uidoc.Document, true, out string sheetLog);

                if (!sheets.Any())
                {
                    return ExportResult.Failure("No valid sheets found for PDF export");
                }

                logger.LogInformation("Starting PDF export for {FileName}, {SheetCount} sheets", request.RevitFileName, sheets.Count);

                // Создаем PDF опции
                PDFExportOptions pdfOptions = CreatePDFOptions(request.RevitFileName,
                    request.UseColorForPdf ? ColorDepthType.Color : ColorDepthType.GrayScale);

                // Выполняем экспорт
                List<ElementId> sheetIds = sheets.Select(s => s.SheetId).ToList();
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
                    logger.LogError("PDF export failed - unknown error");
                    return ExportResult.Failure("PDF export failed - unknown error");
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                logger.LogError(ex, "PDF export failed");
                return ExportResult.Failure($"PDF export exception: {ex.Message}");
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

            if (!collector.Any())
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
