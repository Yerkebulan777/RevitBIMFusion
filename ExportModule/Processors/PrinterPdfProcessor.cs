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
        using var queue = VirtualPrinterQueue.TryAcquire(out string failureReason);

        if (queue is not null)
        {
            var errors = new ErrorCollector();

            VirtualPrinterBase printer = queue.Printer;

            string tempDir = SetupPrintManager(doc, printer, request);

            logger.LogInformation("PDF temp directory: {TempDir}", tempDir);

            IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    PrintFormatGroup(doc, printer.VirtualPrinterName, group, tempDir, errors, request.IsColorEnabled);
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                if (printed.Count == 0)
                {
                    return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
                }

                List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(doc, printed);

                return MergeAndReturn(doc, request, ordered, errors, printed.Count, sheets.Count);
            }
            finally
            {
                printer.ResetToDefaults();
                Directory.Delete(tempDir, recursive: true);
            }
        }

        return ExportResult.Failure(failureReason);
    }


    private static string SetupPrintManager(Document doc, VirtualPrinterBase printer, ExportRequest request)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"{request.RevitFileName}-{printer.VirtualPrinterName}");

        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempDir);

        return DirectoryLocator.EnsureCreated(tempDir);
    }


    private void PrintFormatGroup(Document doc, string printerName, SheetFormatGroup group, string tempPath, ErrorCollector errors, bool isColorEnabled)
    {
        if (manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            PrintSettingsManager.SetupPrintSetting(doc, group.Orientation, paperSize!, printerName, isColorEnabled);

            SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, doc, tempPath));

            if (result.IsFailed)
            {
                errors.AddError("Format {0}: {1} error(s): {2}", group.Format.Name, result.Errors.Count, result.Errors.ToString());
            }

            return;
        }

        errors.AddError("Format {0}: paper size unavailable.", group.Format.Name);
        logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
    }


    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, string tempDir)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: print failed — sheet not found", sheet.SheetNumber);
            return false;
        }

        CropResult crop = TitleBlockHelper.CropViewportsToTitleblock(doc, viewSheet);

        if (!crop.Success)
        {
            logger.LogWarning("Sheet {SheetNumber}: print failed — crop: {Reason}", sheet.SheetNumber, crop.FailureReason ?? "unknown");
            return false;
        }

        TitleBlockHelper.HideElementsOutsideTitleblock(doc, viewSheet, logger);

        string safeNum = sheet.SheetNumber.GetSafeFileName();
        string safeName = sheet.SheetName.GetSafeFileName();

        string tempFile = Path.Combine(tempDir, $"{safeNum}-{safeName}.pdf");

        PrintManager printManager = doc.PrintManager;
        printManager.PrintToFileName = tempFile;

        if (!printManager.SubmitPrint(viewSheet))
        {
            logger.LogWarning("Sheet {SheetNumber}: print failed — SubmitPrint returned false", sheet.SheetNumber);
            return false;
        }

        sheet.TempFilePath = tempFile;
        return FileValidator.VerifyFileWithRetry(tempFile, logger);
    }


    private ExportResult MergeAndReturn(Document doc, ExportRequest request, List<SheetModel> ordered, ErrorCollector errors, int printedCount, int totalCount)
    {
        string finalPath = Path.Combine(request.ExportDirectory, $"{request.RevitFileName}{FileExtension}");

        bool merged = PdfFilesMerger.Combine(ordered, finalPath, logger, out PdfFilesMerger.MergeOutcome outcome);

        logger.LogInformation("PDF print: {Total} total / {Printed} printed / {Merged} merged, {Pages} pages",
            totalCount, printedCount, outcome.MergedSheets, outcome.TotalPages);

        int droppedDuringMerge = ordered.Count - outcome.MergedSheets;

        if (!merged || outcome.TotalPages == 0)
        {
            string msg = errors.ToStringWithSummary("Merge failed");
            return ExportResult.Failure($"PDF merge failed: {totalCount} total / {printedCount} printed / 0 merged " + msg);
        }

        if (droppedDuringMerge > 0)
        {
            string msg = errors.ToStringWithSummary("Incomplete export");
            return ExportResult.Failure($"PDF incomplete: {totalCount} total / {printedCount} printed / {outcome.MergedSheets} merged ({droppedDuringMerge} dropped) " + msg);
        }

        logger.LogInformation("PDF print: done — {Output}", PathNormalizer.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath);
    }



}
