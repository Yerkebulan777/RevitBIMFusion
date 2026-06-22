using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Threading;

using Path = System.IO.Path;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Processors;

/// <summary>PDF-экспорт через виртуальный принтер с группировкой по формату.</summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    SheetExportService sheetExportService,
    SheetFormatGrouper sheetFormatGrouper,
    PaperSizeManager paperSizeManager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    private static long _tempFileCounter;

    /// <summary>Доступен, если установлен хотя бы один виртуальный принтер.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.All.Any(p => p.IsInstalled());

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    // ────────────────────────────────────────────────────────────────────
    //  ExportCore — оркестрация шагов (что и в каком порядке)
    // ────────────────────────────────────────────────────────────────────

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, ExportRequest request)
    {
        string exportDir = GetExportDirectory(request);

        string tempPath = request.TempDirectory;

        logger.LogInformation("PDF export TempPath: {TempPath}", PathHelper.SanitizeForLog(tempPath));

        // Захватить виртуальный принтер
        using var queue = VirtualPrinterQueue.TryAcquire();

        if (queue is null)
        {
            return ExportResult.Failure("No virtual PDF printer available", sheetsCount: sheets.Count, errorsCount: 0);
        }

        var errors = new ErrorCollector();
        List<SheetModel> printed = [];

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.VirtualPrinterName;

        PrintSettingsManager.SetColorMode(doc, request.IsColorEnabled);

        // Настроить PrintManager на виртуальный принтер
        PrintManager printManager = SetupPrintManager(doc, printer, tempPath);

        IReadOnlyList<SheetFormatGroup> groups = sheetFormatGrouper.Group(sheets);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printManager, printerName, group, request, tempPath, printed, errors);
            }
        }
        finally
        {
            printer.ResetToDefaults();
        }

        // Шаг 5: Слить temp-файлы и вернуть результат
        return MergeAndReturn(exportDir, sheets, groups.Count, printed, request.RevitFileName, errors);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисные блоки (как выполнить шаг)
    // ────────────────────────────────────────────────────────────────────

    private static PrintManager SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempPath)
    {
        PrintManager printManager = doc.PrintManager;

        PrintDriverSelector.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempPath);

        return printManager;
    }

    private void PrintFormatGroup(Document doc, PrintManager printManager, string printerName, SheetFormatGroup group, ExportRequest request, string tempPath, List<SheetModel> printed, ErrorCollector errors)
    {
        // Убедиться, что PaperSize существует для данного формата
        if (paperSizeManager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            // Настроить параметры печати для этого формата.
            // SetupPrintSetting бросает исключение при ошибке настройки — это setup-код,
            // и сбой должен пробрасываться, чтобы стек-трейс дошёл до Telegram-бота.
            PrintSettingsManager.SetupPrintSetting(doc, group, paperSize!);

            // Напечатать все листы группы
            SheetExportBatchResult result = sheetExportService.ExportSheets(group.Sheets,
                sheet => TryPrintSingleSheet(sheet, doc, printManager, request.RevitFileName, tempPath, printed),
                stopOnFirstError: request.StopOnFirstError);

            if (result.Errors.HasErrors)
            {
                errors.AddError("Format {0}: {1} error(s): {2}", group.FormatName, result.Errors.Count, result.Errors.ToString());
            }
        }
        else
        {
            errors.AddError("Skipping format group, failed to find or create paper size for {0}.", group.FormatName);
            logger.LogWarning("Skipping format group, failed to find or create paper size for {0}.", group.FormatName);
        }
    }

    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, PrintManager printManager, string revitFileName, string tempPath, List<SheetModel> printed)
    {
        if (doc.GetElement(sheet.ElementId) is ViewSheet viewSheet)
        {
            string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);

            string tempFile = Path.Combine(tempPath, $"{revitFileName}_{Interlocked.Increment(ref _tempFileCounter)}_{safeNumber}.pdf");

            logger.LogDebug("PDF temp file for sheet {Sheet}: {TempFile}", sheet.SheetNumber, PathHelper.SanitizeForLog(tempFile));

            PathHelper.DeleteExistsFile(tempFile);

            try
            {
                printManager.PrintToFileName = tempFile;

                if (printManager.SubmitPrint(viewSheet) && FileValidator.VerifyFileWithRetry(tempFile, logger))
                {
                    sheet.TempFilePath = tempFile;
                    printed.Add(sheet);
                    return true;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "SubmitPrint failed for sheet {Sheet}", sheet.SheetNumber);
                return false;
            }
        }

        return false;
    }

    private ExportResult MergeAndReturn(string exportDir, List<SheetModel> sheets, int groupCount, List<SheetModel> printed, string revitFileName, ErrorCollector errors)
    {
        if (printed.Count > 0)
        {
            // Сортировать по порядку из Project Browser перед merge
            List<SheetModel> ordered = SheetBrowserSorter.SortByBrowserOrder(printed, x => x.GetEffectiveSortKey(), printed[0].IsBrowserDescending);

            string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");

            bool merged = PdfMerger.Combine(ordered, finalPath, logger);

            PathHelper.CleanupFiles(paths: ordered.Select(x => x.TempFilePath), logger: logger);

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

            logger.LogInformation("PDF export completed: {Groups} groups, output={Output}", groupCount, PathHelper.SanitizeForLog(finalPath));

            return ExportResultBuilder.FromSingleFile(finalPath, sheets.Count);
        }

        return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}", sheets.Count, errors.Count);
    }
}
