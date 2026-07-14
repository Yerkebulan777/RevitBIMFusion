using Autodesk.Revit.DB;
using CommonUtils.Diagnostics;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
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
public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService service, PaperSizeManager manager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;

    private const string FileExtension = ".pdf";

    protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        // RevitFileName один и тот же файл не может быть одновременно открыт для печати.
        string tempDir = DirectoryLocator.EnsureCreated(Path.Combine(Path.GetTempPath(), $"{request.RevitFileName}"));

        // Инвариант: весь прогон держит один забронированный принтер.
        using var queue = VirtualPrinterQueue.TryAcquire(out string failureReason);

        if (queue is not null)
        {
            var errors = new ErrorCollector();

            VirtualPrinterBase printer = queue.Printer;
            string printerName = printer.VirtualPrinterName;

            // SelectNewPrintDriver сбрасывает InSession.
            SetupPrintManager(doc, printer, tempDir);

            logger.LogInformation("PDF temp: {TempDir}", tempDir);

            PrintSettingsManager.SetColorMode(doc, request.IsColorEnabled, printerName);

            IReadOnlyList<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    PrintFormatGroup(doc, printerName, group, tempDir, errors);
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                if (printed.Count == 0)
                {
                    return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
                }

                List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(doc, printed);

                return MergeAndReturn(doc, request, sheets.Count, ordered, errors);
            }
            finally
            {
                printer.ResetToDefaults();
                Directory.Delete(tempDir, recursive: true);
            }
        }

        return ExportResult.Failure(failureReason);
    }


    private void SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempDir)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempDir);

        logger.LogInformation("Print ready: {Driver}, file={PrintToFile}", printManager.PrinterName, printManager.PrintToFile);
    }


    private void PrintFormatGroup(Document doc, string printerName, SheetFormatGroup group, string tempPath, ErrorCollector errors)
    {
        if (manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            PrintSettingsManager.SetupPrintSetting(doc, group, paperSize!, printerName);

            SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, doc, tempPath));

            if (result.IsFailed)
            {
                errors.AddError("Format {0}: {1} error(s): {2}", group.FormatName, result.Errors.Count, result.Errors.ToString());
            }

            return;
        }

        errors.AddError("Format {0}: paper size unavailable.", group.FormatName);
        logger.LogWarning("Format {Format}: paper size unavailable", group.FormatName);
    }


    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, string tempDir)
    {
        if (doc.GetElement(sheet.ElementId) is ViewSheet viewSheet)
        {
            logger.LogInformation("Sheet {Number}: crop", sheet.SheetNumber);

            if (TitleBlockHelper.CropViewportsToTitleblock(doc, viewSheet, logger))
            {
                TitleBlockHelper.HideElementsOutsideTitleblock(doc, viewSheet, logger);

                string safeNum = sheet.SheetNumber.GetSafeFileName();
                string safeName = sheet.SheetName.GetSafeFileName();

                string tempFile = Path.Combine(tempDir, $"{safeNum}-{safeName}.pdf");

                PrintManager printManager = doc.PrintManager;
                printManager.PrintToFileName = tempFile;

                if (printManager.SubmitPrint(viewSheet))
                {
                    sheet.TempFilePath = tempFile;
                    return FileValidator.VerifyFileWithRetry(tempFile, logger);
                }
            }
        }

        logger.LogWarning("Sheet {SheetNumber}: print failed", sheet.SheetNumber);
        return false;
    }


    private ExportResult MergeAndReturn(Document doc, ExportRequest request, List<SheetModel> ordered, ErrorCollector errors)
    {
        string finalPath = Path.Combine(request.ExportDirectory, $"{request.RevitFileName}{FileExtension}");

        bool merged = PdfFilesMerger.Combine(ordered, finalPath, logger, out PdfFilesMerger.MergeOutcome outcome);

        logger.LogInformation("PDF summary: merged {Merged}/{PrintedCount}, pages {Pages}", ordered.Count, outcome.MergedSheets, ordered.Count, outcome.TotalPages);

        int droppedDuringMerge = ordered.Count - outcome.MergedSheets;

        if (!merged || outcome.TotalPages == 0)
        {
            string msg = errors.ToStringWithSummary("Merge failed");
            return ExportResult.Failure($"PDF merge failed: merged 0/{ordered.Count} " + msg);
        }

        if (droppedDuringMerge > 0)
        {
            string msg = errors.ToStringWithSummary("Incomplete export");
            return ExportResult.Failure($"PDF incomplete: merged {outcome.MergedSheets}/{ordered.Count} ({droppedDuringMerge} dropped) " + msg);
        }

        logger.LogInformation("PDF done: {Output}", PathNormalizer.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath);
    }



}
