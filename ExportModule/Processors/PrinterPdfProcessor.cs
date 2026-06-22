using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

using Path = System.IO.Path;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Processors;

/// <summary>PDF-экспорт через виртуальный принтер с группировкой по формату.</summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    DirectoryService directoryService,
    SheetExportService sheetExportService,
    PrintSettingsManager printSettingsManager,
    PaperSizeManager paperSizeManager) : SheetProcessorBase(directoryService, logger)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    private ErrorCollector _errors = null!;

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

        // Шаг 1: Захватить виртуальный принтер
        using var queue = VirtualPrinterQueue.TryAcquire();

        if (queue is null)
        {
            return ExportResult.Failure("No virtual PDF printer available", sheetsCount: sheets.Count, errorsCount: 0);
        }

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.PrinterName;

        // Шаг 2: Настроить PrintManager на виртуальный принтер
        PrintManager printManager = SetupPrintManager(doc, printer, tempPath);

        // Цветность одна для всего экспорта — ставится один раз
        printSettingsManager.SetColorMode(doc, request.IsColorEnabled);

        // Шаг 3: Сгруппировать листы по формату и напечатать каждую группу
        logger.LogInformation("Starting PDF printer export {SheetCount} sheets, printer: {Printer}", sheets.Count, printerName);

        _errors = new();

        List<SheetModel> printed = [];

        IReadOnlyList<SheetFormatGroup> groups = paperSizeManager.Group(sheets);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printManager, printerName, group, request, tempPath, printed);
            }
        }
        finally
        {
            try { printer.Restore(); }
            catch (Exception ex) { logger.LogError(ex, "Failed to restore printer settings for {Printer}", printerName); }
            
            try { printSettingsManager.RestoreDefaultSettings(doc, printerName); }
            catch (Exception ex) { logger.LogError(ex, "Failed to restore default print settings for {Printer}", printerName); }
        }

        // Шаг 5: Слить temp-файлы и вернуть результат
        return MergeAndReturn(exportDir, sheets, groups.Count, printed, request.RevitFileName);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисные блоки (как выполнить шаг)
    // ────────────────────────────────────────────────────────────────────

    private static PrintManager SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempPath)
    {
        PrintManager printManager = doc.PrintManager;

        if (!printManager.PrinterName.Equals(printer.PrinterName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printer.PrinterName);
        }

        printManager.PrintToFile = true;

        printer.Initialize(tempPath);

        return printManager;
    }

    private void PrintFormatGroup(Document doc, PrintManager printManager, string printerName, SheetFormatGroup group, ExportRequest request, string tempPath, List<SheetModel> printed)
    {
        // 3a: Убедиться, что PaperSize существует для данного формата
        if (!paperSizeManager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            _errors.AddError("Skipping format group, failed to find or create paper size for {0}.", group.FormatName);
            logger.LogWarning("Skipping format group, failed to find or create paper size for {0}.", group.FormatName);

            return;
        }

        // 3b: Настроить параметры печати для этого формата
        if (!printSettingsManager.SetupPrintSetting(doc, group, paperSize))
        {
            _errors.AddError("Failed to setup print setting for {0}", group.FormatName);
            logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
            return;
        }

        // 3c: Напечатать все листы группы
        SheetExportBatchResult groupResult = sheetExportService.ExportSheets(group.Sheets,
            sheet => TryPrintSingleSheet(sheet, doc, printManager, request.RevitFileName, tempPath, printed),
            stopOnFirstError: request.StopOnFirstError);

        if (groupResult.Errors.HasErrors)
        {
            _errors.AddError("Format {0}: {1} error(s): {2}",
                group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
        }
    }

    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, PrintManager printManager, string revitFileName, string tempPath, List<SheetModel> printed)
    {
        if (doc.GetElement(sheet.ElementId) is ViewSheet viewSheet)
        {
            string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);

            string tempFile = Path.Combine(tempPath, $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");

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

    private ExportResult MergeAndReturn(
        string exportDir,
        List<SheetModel> sheets,
        int groupCount,
        List<SheetModel> printed,
        string revitFileName)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {_errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
        }

        // Сортировать по порядку из Project Browser перед merge
        List<SheetModel> ordered = SheetBrowserSorter.SortByBrowserOrder(
            printed,
            x => x.GetEffectiveSortKey(),
            printed[0].IsBrowserDescending);

        string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");
        bool merged = PdfMerger.Combine(ordered, finalPath, logger);
        PathHelper.CleanupFiles(ordered.Select(x => x.TempFilePath), logger);

        if (!merged)
        {
            return ExportResult.Failure(
                $"PDF merge failed after {printed.Count}/{sheets.Count} sheets printed. "
                + _errors.ToStringWithSummary("Merge failed"),
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
        }

        if (_errors.HasErrors)
        {
            return ExportResult.Failure(
                $"Exported {printed.Count}/{sheets.Count} sheets to {finalPath}. "
                + _errors.ToStringWithSummary("Partial success"),
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
        }

        logger.LogInformation(
            "PDF export completed across {GroupCount} format groups: {Output}",
            groupCount, PathHelper.SanitizeForLog(finalPath));

        return ExportResultBuilder.FromSingleFile(finalPath, sheets.Count);
    }
}
