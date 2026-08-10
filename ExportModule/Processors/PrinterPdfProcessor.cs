using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;
using System.Text;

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
            var errors = new StringBuilder();
            int errorCount = 0;

            VirtualPrinterBase printer = queue.Printer;

            string tempDir = SetupPrintManager(uidoc.Document, printer, request);

            logger.LogInformation("PDF temp directory: {TempDir}", tempDir);

            IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    PrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, errors, ref errorCount, request.IsColorEnabled);
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                if (printed.Count == 0)
                {
                    return ExportResult.Failure(
                        $"Сбой печати PDF — не напечатан ни один лист из {sheets.Count}. "
                        + FormatErrors(errors, errorCount, "Все группы печати завершились с ошибкой"));
                }

                // Инвариант контракта: нет частичного успеха — merge только при полном наборе листов.
                if (printed.Count != sheets.Count)
                {
                    return ExportResult.Failure(
                        $"Сбой печати PDF — напечатано {printed.Count} из {sheets.Count}. "
                        + FormatErrors(errors, errorCount, "Не все листы напечатаны"));
                }

                List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(uidoc.Document, printed);

                return MergeAndReturn(request, ordered, errors, errorCount, printed.Count, sheets.Count);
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
        // Уникальный каталог на запуск — иначе leftover PDF от прошлого сбоя даёт
        // Revit "The files already exist!" на SubmitPrint (см. лог S9 ОРС04).
        string tempDir = Path.Combine(
            Path.GetTempPath(),
            $"{request.RevitFileName}-{printer.VirtualPrinterName}-{Guid.NewGuid():N}");

        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempDir);

        return DirectoryLocator.EnsureCreated(tempDir);
    }


    private void PrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, StringBuilder errors, ref int errorCount, bool isColorEnabled)
    {
        if (manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, isColorEnabled);

            SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath));

            if (result.IsFailed)
            {
                AppendError(errors, ref errorCount, "Format {0}: {1} error(s): {2}", group.Format.Name, result.ErrorCount, result.Errors);
            }

            return;
        }

        AppendError(errors, ref errorCount, "Format {0}: paper size unavailable.", group.Format.Name);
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

        sheet.ViewportCount = viewSheet.GetAllViewports().Count;

        string tempFile = Path.Combine(tempDir, $"{sheet.SheetNumber.GetSafeFileName()}.pdf");

        if (!SheetPrintHelper.TryPrintSheetToFile(uidoc, viewSheet, tempFile, logger))
        {
            return false;
        }

        if (!FileValidator.VerifyFileWithRetry(tempFile, logger))
        {
            return false;
        }

        sheet.TempFilePath = tempFile;
        return true;
    }


    private ExportResult MergeAndReturn(ExportRequest request, List<SheetModel> ordered, StringBuilder errors, int errorCount, int printedCount, int totalCount)
    {
        string finalPath = request.OutputFilePath!;

        LogMergeOrder(ordered);

        if (PdfFilesMerger.TryCombine(ordered, finalPath, logger, out int mergedSheets, out string? mergeFailure))
        {
            logger.LogInformation("PDF print: {Total} total / {Printed} printed / {Merged} merged", totalCount, printedCount, mergedSheets);

            return ExportResult.Success(finalPath);
        }

        string reason = string.IsNullOrWhiteSpace(mergeFailure) ? "Слияние не удалось" : mergeFailure!;
        return ExportResult.Failure(
            FormatErrors(
                errors,
                errorCount,
                $"Сбой слияния PDF — напечатано {printedCount} из {totalCount}, слито {mergedSheets}: {reason}"));
    }


    private static void AppendError(StringBuilder errors, ref int errorCount, string format, params object?[] args)
    {
        _ = errors.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, format, args);
        _ = errors.AppendLine();
        errorCount++;
    }


    private static string FormatErrors(StringBuilder errors, int errorCount, string summary) =>
        errorCount == 0 ? summary : summary + Environment.NewLine + errors;


    private void LogMergeOrder(IReadOnlyList<SheetModel> ordered)
    {
        logger.LogInformation("PDF merge order ({Count} sheets, Project Browser):", ordered.Count);

        for (int i = 0; i < ordered.Count; i++)
        {
            SheetModel sheet = ordered[i];

            logger.LogInformation(
                "PDF merge [{Index}/{Total}]: Sheet {SheetNumber}, {ViewportCount} viewport(s)",
                i + 1,
                ordered.Count,
                sheet.SheetNumber,
                sheet.ViewportCount);
        }
    }
}
