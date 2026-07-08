using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Diagnostics;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Processors;

/// <summary>PDF-экспорт через виртуальный принтер.</summary>
public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService sheetExportService, PaperSizeManager paperSizeManager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;
    private const string FileExtension = ".pdf";

    /// <summary>Доступен при установленном PDF-принтере.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.AnyPrinterInstalled();

    protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        // Инвариант: весь прогон держит один забронированный принтер.
        using var queue = VirtualPrinterQueue.TryAcquire(out string failureReason);

        if (queue is null)
        {
            return ExportResult.Failure(failureReason);
        }

        // RevitFileName защищает от параллельного экспорта того же файла через другой принтер так как один и тот же файл не может быть одновременно открыт для печати.
        string tempDir = DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), $"{request.RevitFileName}"));

        logger.LogInformation("PDF temp: {TempDir}", tempDir);

        var errors = new ErrorCollector();

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.VirtualPrinterName;

        // SelectNewPrintDriver сбрасывает InSession.
        SetupPrintManager(doc, printer, tempDir);

        PrintSettingsManager.SetColorMode(doc, request.IsColorEnabled, printerName);

        IReadOnlyList<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printerName, group, tempDir, errors);
            }

            // TempFilePath ставится только при успешной печати листа.
            List<SheetModel> printed = [.. sheets.Where(s => s.TempFilePath is not null)];

            return MergeAndReturn(doc, request, sheets.Count, printed, errors);
        }
        finally
        {
            printer.ResetToDefaults();
            try
            { Directory.Delete(tempDir, recursive: true); }
            catch (IOException ex) { logger.LogWarning(ex, "Temp cleanup failed: {Dir}", tempDir); }
        }
    }

    private void SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempPath)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempPath);

        logger.LogInformation("Print ready: {Driver}, file={PrintToFile}",
            printManager.PrinterName, printManager.PrintToFile);
    }

    private void PrintFormatGroup(Document doc, string printerName, SheetFormatGroup group, string tempPath, ErrorCollector errors)
    {
        if (paperSizeManager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            PrintSettingsManager.SetupPrintSetting(doc, group, paperSize!, printerName);

            SheetExportBatchResult result = sheetExportService.ExportSheets(group.Sheets,
                sheet => TryPrintSingleSheet(sheet, doc, tempPath));

            if (result.SkippedCount > 0)
            {
                logger.LogWarning("Format {Format}: stopped, skipped {Skipped}/{Total}",
                    group.FormatName, result.SkippedCount, result.TotalCount);
            }

            if (result.Errors.HasErrors)
            {
                errors.AddError("Format {0}: {1} error(s): {2}", group.FormatName, result.Errors.Count, result.Errors.ToString());
            }
        }
        else
        {
            errors.AddError("Format {0}: paper size unavailable.", group.FormatName);
            logger.LogWarning("Format {Format}: paper size unavailable", group.FormatName);
        }
    }

    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, string tempPath)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            // Лист мог быть удалён после сбора.
            logger.LogWarning("Sheet {SheetNumber}: not ViewSheet ({Id})", sheet.SheetNumber, sheet.ElementId);
            return false;
        }

        logger.LogInformation("Sheet {Number}: crop", sheet.SheetNumber);

        Action? restoreCrops = TitleBlockHelper.CropViewportsToTitleblock(doc, viewSheet, logger);
        TitleBlockHelper.HideElementsOutsideTitleblock(doc, viewSheet, logger);

        try
        {
            string safeNumber = PathNormalizer.GetAsciiSafeFileName(sheet.SheetNumber);
            string safeName = PathNormalizer.GetAsciiSafeFileName(sheet.SheetName);

            string tempFile = Path.Combine(tempPath, $"{safeNumber}_{safeName}.pdf");

            PrintManager printManager = doc.PrintManager;
            printManager.PrintToFileName = tempFile;

            if (!printManager.SubmitPrint(viewSheet))
            {
                logger.LogWarning("Sheet {SheetNumber}: print failed", sheet.SheetNumber);
                return false;
            }

            if (!FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                logger.LogWarning("Sheet {SheetNumber}: PDF missing", sheet.SheetNumber);
                return false;
            }

            sheet.TempFilePath = tempFile;
            return true;
        }
        finally
        {
            restoreCrops?.Invoke();
        }
    }

    private ExportResult MergeAndReturn(Document doc, ExportRequest request, int totalSheetCount, List<SheetModel> printed, ErrorCollector errors)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
        }

        List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(doc, printed);

        string finalPath = Path.Combine(request.ExportDirectory, $"{request.RevitFileName}{FileExtension}");

        bool merged = PdfMerger.Combine(ordered, finalPath, logger, out PdfMerger.MergeOutcome outcome);

        logger.LogInformation("PDF summary: printed {Printed}/{Total}, merged {Merged}/{PrintedCount}, pages {Pages}",
            printed.Count, totalSheetCount, outcome.MergedSheets, printed.Count, outcome.TotalPages);

        if (!merged || !outcome.HasOutput)
        {
            return ExportResult.Failure(
                $"PDF merge failed: printed {printed.Count}/{totalSheetCount}, 0 pages. "
                + errors.ToStringWithSummary("Merge failed"));
        }

        if (outcome.MergedSheets < totalSheetCount)
        {
            int missingFromPrint = totalSheetCount - printed.Count;
            int droppedDuringMerge = printed.Count - outcome.MergedSheets;

            return ExportResult.Failure(
                $"PDF incomplete: printed {printed.Count}/{totalSheetCount} ({missingFromPrint} failed), "
                + $"merged {outcome.MergedSheets}/{printed.Count} ({droppedDuringMerge} dropped). "
                + errors.ToStringWithSummary("Incomplete export"));
        }

        logger.LogInformation("PDF done: {Output}", PathNormalizer.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath);
    }
}
