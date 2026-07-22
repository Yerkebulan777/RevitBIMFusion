using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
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


    protected override ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        using var queue = VirtualPrinterQueue.TryAcquire(logger, out string failureReason);

        if (queue is not null)
        {
            var errors = new ErrorCollector();

            VirtualPrinterBase printer = queue.Printer;

            string tempDir = SetupPrintManager(uidoc.Document, printer, request);

            logger.LogInformation("PDF temp directory: {TempDir}", tempDir);

            IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    PrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, errors, request.IsColorEnabled);
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                if (printed.Count == 0)
                {
                    return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
                }

                List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(uidoc.Document, printed);

                return MergeAndReturn(request, ordered, errors, printed.Count, sheets.Count);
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


    private void PrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, ErrorCollector errors, bool isColorEnabled)
    {
        if (manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, isColorEnabled);

            SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath));

            if (result.IsFailed)
            {
                errors.AddError("Format {0}: {1} error(s): {2}", group.Format.Name, result.Errors.Count, result.Errors.ToString());
            }

            return;
        }

        errors.AddError("Format {0}: paper size unavailable.", group.Format.Name);
        logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
    }


    private bool TryPrintSingleSheet(SheetModel sheet, UIDocument uidoc, string tempDir)
    {
        Document doc = uidoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: print failed — sheet not found", sheet.SheetNumber);
            return false;
        }

        // Открываем лист как активный вид и закрываем прочие открытые виды:
        // нерегенерированные графики в невидимых видах при печати искажаются/не отрисовываются.
        ViewHelper.OpenView(uidoc, viewSheet, logger);

        // Regenerate() вне транзакции падает с "Modification of the document is forbidden",
        // если до этого (например, настройка PrintManager) остались непримененные изменения.
        TransactionHelper.CreateTransaction(doc, "Regenerate before crop", () => doc.Regenerate());

        CropResult crop = TitleBlockHelper.CropAndHideOutsideTitleblock(doc, viewSheet, logger);

        if (!crop.Success)
        {
            logger.LogWarning("Sheet {SheetNumber}: print failed — crop: {Reason}", sheet.SheetNumber, crop.FailureReason ?? "unknown");
            return false;
        }

        TransactionHelper.CreateTransaction(doc, "Regenerate after crop", () => doc.Regenerate());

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


    private ExportResult MergeAndReturn(ExportRequest request, List<SheetModel> ordered, ErrorCollector errors, int printedCount, int totalCount)
    {
        string finalPath = request.OutputFilePath!;

        if (PdfFilesMerger.TryCombine(ordered, finalPath, logger, out int mergedSheets))
        {
            logger.LogInformation("PDF print: {Total} total / {Printed} printed / {Merged} merged", totalCount, printedCount, mergedSheets);

            return ExportResult.Success(finalPath);
        }

        return ExportResult.Failure($"PDF merge failed: {totalCount} total / {printedCount} printed / 0 merged " + errors.ToStringWithSummary("Merge failed"));
    }



}
