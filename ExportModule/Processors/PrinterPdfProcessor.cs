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

            string tempDir = CreateTempDirectory(request);
            SetupPrintManager(uidoc.Document, printer, tempDir);

            logger.LogInformation("PDF temp: {TempDir}", tempDir);

            IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    // Первая ошибка группы — конец выполнения: остальные группы не печатаем, merge не вызываем.
                    if (!TryPrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, errors, ref errorCount, request.IsColorEnabled, request.RevitFileName))
                    {
                        break;
                    }
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                // Инвариант контракта: нет частичного успеха — merge только при полном наборе листов.
                if (printed.Count != sheets.Count)
                {
                    return ExportResult.Failure(
                        SheetExportService.BuildIncompleteBatchMessage(
                            new BatchFailureSpec(
                                "Сбой печати PDF",
                                "не напечатан ни один лист",
                                "напечатано",
                                "merge не выполняется"),
                            printed.Count,
                            sheets.Count,
                            details: BuildMissingSheetsDetails(sheets),
                            errors));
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


    private static void SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempDir)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempDir);
    }


    private bool TryPrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, StringBuilder errors, ref int errorCount, bool isColorEnabled, string revitFileName)
    {
        if (!manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            AppendError(errors, ref errorCount, "Format {0}: paper size unavailable.", group.Format.Name);
            logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
            return false;
        }

        PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, isColorEnabled);

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath, revitFileName));

        if (!result.IsFailed)
        {
            return true;
        }

        AppendError(errors, ref errorCount, "Format {0}: {1} error(s): {2}", group.Format.Name, result.ErrorCount, result.Errors);
        return false;
    }


    private bool TryPrintSingleSheet(SheetModel sheet, UIDocument uidoc, string tempDir, string revitFileName)
    {
        Document doc = uidoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        sheet.ViewportCount = viewSheet.GetAllViewports().Count;

        sheet.ExportName = StringHelper.BuildSheetExportName(revitFileName, sheet.SheetNumber, sheet.SheetName);

        string tempFile = Path.Combine(tempDir, $"{sheet.ExportName}.pdf");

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
            logger.LogInformation("PDF done: {Merged}/{Total} sheets", mergedSheets, totalCount);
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


    /// <summary>Список ненапечатанных листов (до 30 + «и ещё N») — вокабулярий печати, только у PDF.</summary>
    private static string BuildMissingSheetsDetails(IReadOnlyCollection<SheetModel> sheets)
    {
        List<string> missing = [.. sheets.Where(s => s.TempFilePath is null).Select(s => s.SheetNumber)];

        const int maxListed = 30;
        string list = missing.Count <= maxListed
            ? string.Join(", ", missing)
            : string.Join(", ", missing.Take(maxListed)) + $" и ещё {missing.Count - maxListed}";
        return $" Не напечатаны: {list}.";
    }


    /// <summary>Порядок merge — важная диагностика; детали в StringBuilder, один Log*.</summary>
    private void LogMergeOrder(IReadOnlyList<SheetModel> ordered)
    {
        var sb = new StringBuilder();
        _ = sb.Append("PDF merge order (").Append(ordered.Count).Append(" sheets, Project Browser):");

        for (int i = 0; i < ordered.Count; i++)
        {
            SheetModel sheet = ordered[i];
            _ = sb.AppendLine()
                .Append('[').Append(i + 1).Append('/').Append(ordered.Count).Append("] Sheet ")
                .Append(sheet.SheetNumber)
                .Append(", ")
                .Append(sheet.ViewportCount)
                .Append(" viewport(s)");
        }

        logger.LogInformation("{MergeOrder}", sb.ToString());
    }
}
