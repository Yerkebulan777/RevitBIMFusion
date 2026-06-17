using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

using Path = System.IO.Path;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Processors;

/// <summary>
/// PDF-экспорт через виртуальный принтер. Группирует листы по физическому
/// формату (A4, A3, A2, A1, A0, Custom) и для каждой группы устанавливает
/// свой <c>PrintSetting</c> с правильным PaperSize + PageOrientation.
/// </summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    DirectoryService directoryService,
    PrinterPdfConfig config,
    SheetExportService sheetExportService,
    PdfMerger pdfMerger,
    PrintSettingsManager printSettingsManager,
    CustomPaperSizeManager paperSizeManager) : SheetProcessorBase(logger, directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>Кнопка доступна только если принтер реально установлен в Windows.</summary>
    public override bool CanExport(UIDocument uidoc) => CustomPaperSizeManager.IsPrinterInstalled(config.PrinterName);

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        logger.LogInformation("Starting PDF printer export {SheetCount} sheets, printer: {Printer}", sheets.Count, config.PrinterName);

        PrintManager printManager = doc.PrintManager;

        if (!string.IsNullOrEmpty(config.PrinterName) && !printManager.PrinterName.Equals(config.PrinterName, StringComparison.OrdinalIgnoreCase))
            printManager.SelectNewPrintDriver(config.PrinterName);

        printManager.PrintToFile = true;

        string tempDir = Path.GetTempPath();
        string revitFileName = request.RevitFileName;
        ErrorCollector errors = new();
        List<(SheetModel Sheet, string TempFilePath)> printed = [];

        IReadOnlyList<SheetFormatGroup> groups = paperSizeManager.Group(sheets);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                paperSizeManager.GetOrCreatePaperSize(config.PrinterName, group.MinSideMm, group.MaxSideMm, out SysPaperSize? paperSize);

                if (!printSettingsManager.SetupPrintSetting(doc, config.PrinterName, group.FormatName, group.Orientation, group.IsColorEnabled, paperSize))
                {
                    errors.AddError("Failed to setup print setting for {Format}", group.FormatName);
                    logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
                    continue;
                }

                SheetExportBatchResult groupResult = sheetExportService.ExportSheets(
                    group.Sheets,
                    sheet => TryPrintSheet(sheet, doc, printManager, tempDir, revitFileName, printed),
                    stopOnFirstError: !config.ContinueOnError);

                if (groupResult.Errors.HasErrors)
                    errors.AddError("Format {Format}: {ErrorCount} error(s): {Details}", group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
            }
        }
        finally
        {
            printSettingsManager.RestoreDefaultSettings(doc, config.PrinterName);
        }

        return FinalizeExport(exportDir, sheets, groups.Count, printed, errors, revitFileName);
    }

    private bool TryPrintSheet(
        SheetModel sheet,
        Document doc,
        PrintManager printManager,
        string tempDir,
        string revitFileName,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
            return false;

        string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);
        string tempFile = Path.Combine(tempDir, $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");
        PathHelper.DeleteExistsFile(tempFile);

        try
        {
            printManager.PrintToFileName = tempFile;
            bool submitted = printManager.SubmitPrint(viewSheet);

            if (submitted && FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                printed.Add((sheet, tempFile));
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "SubmitPrint failed for sheet {Sheet} (printer: {Printer})",
                sheet.SheetNumber, config.PrinterName);
            return false;
        }
    }

    private ExportResult FinalizeExport(
        string exportDir,
        List<SheetModel> sheets,
        int groupCount,
        List<(SheetModel Sheet, string TempFilePath)> printed,
        ErrorCollector errors,
        string revitFileName)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: errors.Count);
        }

        List<(SheetModel Sheet, string TempFilePath)> ordered = [.. printed.OrderBy(x => x.Sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)];
        string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");
        bool merged = pdfMerger.Combine(ordered, finalPath);
        PathHelper.CleanupFiles(ordered.Select(x => x.TempFilePath), logger);

        if (!merged)
        {
            return ExportResult.Failure(
                $"PDF merge failed after {printed.Count}/{sheets.Count} sheets printed. "
                + errors.ToStringWithSummary("Merge failed"),
                sheetsCount: sheets.Count, errorsCount: errors.Count);
        }

        if (errors.HasErrors)
        {
            return ExportResult.Failure(
                $"Exported {printed.Count}/{sheets.Count} sheets to {finalPath}. "
                + errors.ToStringWithSummary("Partial success"),
                sheetsCount: sheets.Count, errorsCount: errors.Count);
        }

        long outputSizeBytes = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;

        logger.LogInformation(
            "PDF export completed across {GroupCount} format groups: {Output}",
            groupCount, PathHelper.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath, TimeSpan.Zero,
            sheetsCount: sheets.Count, outputSizeBytes: outputSizeBytes);
    }
}
