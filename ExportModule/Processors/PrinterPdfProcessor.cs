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
    CustomPaperSizeManager paperSizeManager) : SheetProcessorBase(directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>Доступен, если установлен хотя бы один виртуальный принтер.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.All.Any(p => p.IsInstalled());

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    // ────────────────────────────────────────────────────────────────────
    //  ExportCore — оркестрация шагов (что и в каком порядке)
    // ────────────────────────────────────────────────────────────────────

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        // Полный путь системной temp-папки — печатаем один раз на экспорт,
        // чтобы в логах был виден реальный каталог, куда виртуальный принтер пишет PDF.
        string tempPath = Path.GetTempPath();
        logger.LogInformation("PDF export TempPath: {TempPath}", PathHelper.SanitizeForLog(tempPath));

        // Шаг 1: Захватить виртуальный принтер
        using var queue = VirtualPrinterQueue.TryAcquire(TimeSpan.FromMinutes(30));
        if (queue is null)
        {
            return ExportResult.Failure(
                "No virtual PDF printer available (PDF24/PDFCreator not installed or queue timeout)",
                sheetsCount: sheets.Count, errorsCount: 0);
        }

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.PrinterName;

        // Шаг 2: Настроить PrintManager на виртуальный принтер
        PrintManager printManager = SetupPrintManager(doc, printer, printerName);

        // Цветность одна для всего экспорта (не зависит от формата листа) — ставится один раз
        printSettingsManager.SetColorMode(doc, printerName, sheets[0].IsColorEnabled);

        // Шаг 3: Сгруппировать листы по формату и напечатать каждую группу
        logger.LogInformation("Starting PDF printer export {SheetCount} sheets, printer: {Printer}",
            sheets.Count, printerName);

        ErrorCollector errors = new();
        List<(SheetModel Sheet, string TempFilePath)> printed = [];
        IReadOnlyList<SheetFormatGroup> groups = paperSizeManager.Group(sheets, printerName);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printManager, printerName, group, request, errors, printed);
            }
        }
        finally
        {
            // Шаг 4: Восстановить принтер и настройки печати
            printer.Restore();
            printSettingsManager.RestoreDefaultSettings(doc, printerName);
        }

        // Шаг 5: Слить temp-файлы и вернуть результат
        return MergeAndReturn(exportDir, sheets, groups.Count, printed, errors, request.RevitFileName);
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисные блоки (как выполнить шаг)
    // ────────────────────────────────────────────────────────────────────

    /// <summary>Настраивает PrintManager на указанный виртуальный принтер.</summary>
    private static PrintManager SetupPrintManager(Document doc, VirtualPrinterBase printer, string printerName)
    {
        PrintManager printManager = doc.PrintManager;
        if (!printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }
        printManager.PrintToFile = true;

        printer.Initialize(Path.GetTempPath());
        return printManager;
    }

    /// <summary>Печатает одну группу листов одинакового формата.</summary>
    private void PrintFormatGroup(
        Document doc,
        PrintManager printManager,
        string printerName,
        SheetFormatGroup group,
        ExportRequest request,
        ErrorCollector errors,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        // 3a: Убедиться, что PaperSize существует для данного формата
        if (!paperSizeManager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            errors.AddError("Failed to find or create paper size for {0} ({1}x{2}mm)",
                group.FormatName, group.MinSideMm, group.MaxSideMm);
            logger.LogWarning(
                "Skipping format group {Format} - paper size {Min}x{Max}mm is unavailable on printer {Printer}",
                group.FormatName, group.MinSideMm, group.MaxSideMm, printerName);
            return;
        }

        // 3b: Настроить параметры печати для этого формата
        if (!printSettingsManager.SetupPrintSetting(doc, printerName, group, paperSize))
        {
            errors.AddError("Failed to setup print setting for {0}", group.FormatName);
            logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
            return;
        }

        // 3c: Напечатать все листы группы
        SheetExportBatchResult groupResult = sheetExportService.ExportSheets(
            group.Sheets,
            sheet => TryPrintSingleSheet(sheet, doc, printManager, printerName, request.RevitFileName, printed),
            stopOnFirstError: request.StopOnFirstError);

        if (groupResult.Errors.HasErrors)
        {
            errors.AddError("Format {0}: {1} error(s): {2}",
                group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
        }
    }

    /// <summary>Печатает один лист во временный PDF-файл. Возвращает true при успехе.</summary>
    private bool TryPrintSingleSheet(
        SheetModel sheet,
        Document doc,
        PrintManager printManager,
        string printerName,
        string revitFileName,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            return false;
        }

        string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);
        string tempFile = Path.Combine(
            Path.GetTempPath(), $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");
        PathHelper.DeleteExistsFile(tempFile);
        logger.LogDebug("PDF temp file for sheet {Sheet} (printer: {Printer}): {TempFile}",
            sheet.SheetNumber, printerName, PathHelper.SanitizeForLog(tempFile));

        try
        {
            printManager.PrintToFileName = tempFile;
            if (!printManager.SubmitPrint(viewSheet) || !FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                return false;
            }

            printed.Add((sheet, tempFile));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SubmitPrint failed for sheet {Sheet} (printer: {Printer})",
                sheet.SheetNumber, printerName);
            return false;
        }
    }

    /// <summary>Сливает временные PDF, чистит temp-файлы и возвращает результат.</summary>
    private ExportResult MergeAndReturn(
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

        // Сортировать по порядку из Project Browser перед merge
        List<(SheetModel Sheet, string TempFilePath)> ordered = SheetBrowserSorter.SortByBrowserOrder(
            printed,
            x => x.Sheet.GetEffectiveSortKey(),
            printed[0].Sheet.IsBrowserDescending);

        string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");
        bool merged = PdfMerger.Combine(ordered, finalPath, logger);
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

        logger.LogInformation(
            "PDF export completed across {GroupCount} format groups: {Output}",
            groupCount, PathHelper.SanitizeForLog(finalPath));

        return ExportResultBuilder.FromMergedPdf(finalPath, sheets.Count,
            File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0);
    }
}
