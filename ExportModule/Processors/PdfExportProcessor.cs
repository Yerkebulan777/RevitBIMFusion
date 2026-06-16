using Autodesk.Revit.DB;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

namespace ExportModule.Processors
{
    // PDFExportOptions добавлен в Revit 2022. В R19 PDF-экспорт недоступен — координатор регистрирует его условно.
#if !REVIT2019
    public class PdfExportProcessor(ILogger<PdfExportProcessor> logger, DirectoryService directoryService) : BaseSheetExportProcessor(logger, directoryService)
    {
        public override ExportType Type => ExportType.Pdf;
        public override string FileExtension => ".pdf";
        public override string FolderName => "03_PDF";

        protected override string GetExportDirectory(ExportRequest request) =>
            Path.Combine(request.BaseExportDirectory, FolderName);

        protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
        {
            string outputFilePath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");

            logger.LogInformation("Starting PDF export for {FileName}, {SheetCount} sheets", request.RevitFileName, sheets.Count);

            PDFExportOptions pdfOptions = CreatePDFOptions(request.RevitFileName,
                request.UseColorForPdf ? ColorDepthType.Color : ColorDepthType.GrayScale);

            List<ElementId> sheetIds = new(sheets.Count);
            foreach (SheetModel sheet in sheets)
            {
                sheetIds.Add(sheet.SheetId);
            }

            bool success = doc.Export(exportDir, sheetIds, pdfOptions);

            if (success)
            {
                logger.LogInformation("PDF export completed, {SheetCount} sheets", sheets.Count);
                return ExportResult.Success(outputFilePath, TimeSpan.Zero);
            }
            else
            {
                logger.LogError("PDF export failed - Revit API returned false");
                return ExportResult.Failure("PDF export failed: Revit API returned false.");
            }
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
    }
#endif
}
