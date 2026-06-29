using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Diagnostics;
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
public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService sheetExportService, PaperSizeManager paperSizeManager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;
    private const string FileExtension = ".pdf";
    private const string FolderName = "03_PDF";

    private static long _tempFileCounter;

    /// <summary>Доступен, если установлен хотя бы один виртуальный принтер.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.AnyPrinterInstalled();

    protected override ExportResult ExportCore(Document doc, IEnumerable<SheetModel> sheets, ExportRequest request)
    {
        // Материализуем один раз: SheetFormatGrouper и MergeAndReturn ниже перечисляют коллекцию.
        List<SheetModel> sheetList = sheets.ToList();
        string tempPath = request.TempDirectory;

        string exportDir = GetExportDirectory(request);

        logger.LogInformation("PDF export TempPath: {TempPath}", PathHelper.SanitizeForLog(tempPath));

        using var queue = VirtualPrinterQueue.TryAcquire();

        if (queue is null)
        {
            return ExportResult.Failure("No virtual PDF printer available");
        }

        List<SheetModel> printed = [];
        var errors = new ErrorCollector();

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.VirtualPrinterName;

        // Настроить PrintManager на виртуальный принтер до применения настроек:
        // SelectNewPrintDriver сбрасывает InSession — см. EnsureSelected remarks.
        PrintManager printManager = SetupPrintManager(doc, printer, tempPath);

        PrintSettingsManager.SetColorMode(doc, request.IsColorEnabled);

        IReadOnlyList<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheetList, logger);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printerName, group, request, tempPath, printed, errors);
            }
        }
        finally
        {
            printer.ResetToDefaults();
        }

        // Шаг 5: Слить temp-файлы и вернуть результат
        return MergeAndReturn(doc, exportDir, sheetList.Count, groups.Count, printed, request.RevitFileName, errors);
    }

    private PrintManager SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempPath)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempPath);

        // Подтверждение: драйвер реально выбран в PrintManager Revit, печать в файл включена.
        logger.LogInformation("PrintManager ready: driver={Driver}, PrintToFile={PrintToFile}",
            printManager.PrinterName, printManager.PrintToFile);

        return printManager;
    }

    private void PrintFormatGroup(Document doc, string printerName, SheetFormatGroup group, ExportRequest request, string tempPath, List<SheetModel> printed, ErrorCollector errors)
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
                sheet => TryPrintSingleSheet(sheet, doc, request.RevitFileName, tempPath, printed),
                stopOnFirstError: request.StopOnFirstError);

            if (result.SkippedCount > 0)
            {
                logger.LogWarning("Format {Format}: stopped on first error — {Skipped} of {Total} sheet(s) not processed (stopOnFirstError=true)",
                    group.FormatName, result.SkippedCount, result.TotalCount);
            }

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

    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, string revitFileName, string tempPath, List<SheetModel> printed)
    {
        if (doc.GetElement(sheet.ElementId) is ViewSheet viewSheet)
        {
            string safeNumber = PathHelper.GetAsciiSafeFileName(sheet.SheetNumber);

            // Общая temp-папка логируется один раз в ExportCore; per-sheet пути только засоряют лог.
            // Успешный прогресс каждого листа логируется в SheetExportService ("Exported sheet ...").
            // Здесь остаётся только логирование ошибок (SubmitPrint=false, PDF не создан).
            string tempFile = Path.Combine(tempPath, $"{revitFileName}_{Interlocked.Increment(ref _tempFileCounter)}_{safeNumber}.pdf");

            PrintManager printManager = doc.PrintManager;

            // Удалить остаток от прошлых прогонов: _tempFileCounter обнуляется при каждом
            // старте процесса TaskExecutor, поэтому имена temp-файлов совпадают между
            // запусками для одного .rvt. Revit.SubmitPrint бросает
            // InvalidOperationException("The files already exist!"), если файл по пути
            // PrintToFileName уже существует на момент отправки задания на печать.
            PathHelper.DeleteExistsFile(tempFile, logger);

            printManager.PrintToFileName = tempFile;

            if (!printManager.SubmitPrint(viewSheet))
            {
                logger.LogWarning("Sheet {SheetNumber} ({SheetName}): SubmitPrint returned false", sheet.SheetNumber, sheet.SheetName);
                return false;
            }

            if (!FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                logger.LogWarning("Sheet {SheetNumber} ({SheetName}): print job accepted but PDF not produced (driver name mismatch or slow spool) — see 'Recent files' above",
                    sheet.SheetNumber, sheet.SheetName);
                return false;
            }

            sheet.TempFilePath = tempFile;
            printed.Add(sheet);
            return true;
        }

        return false;
    }

    private ExportResult MergeAndReturn(Document doc, string exportDir, int totalSheetCount, int groupCount, List<SheetModel> printed, string revitFileName, ErrorCollector errors)
    {
        if (printed.Count > 0)
        {
            // Сортировать по порядку из Project Browser перед merge
            List<SheetModel> ordered = OrderByBrowser(doc, printed);

            string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");

            bool merged = PdfMerger.Combine(ordered, finalPath, logger);

            PathHelper.CleanupFiles(paths: ordered.Select(x => x.TempFilePath), logger: logger);

            if (!merged)
            {
                return ExportResult.Failure(
                    $"PDF merge failed after {printed.Count}/{totalSheetCount} sheets printed. "
                    + errors.ToStringWithSummary("Merge failed"));
            }

            if (errors.HasErrors)
            {
                int missing = totalSheetCount - printed.Count;
                return ExportResult.Partial(
                    $"Exported {printed.Count}/{totalSheetCount} sheets to {PathHelper.SanitizeForLog(finalPath)}. "
                    + $"{missing} sheet(s) missing. "
                    + errors.ToStringWithSummary("Failed sheets"));
            }

            logger.LogInformation("PDF export completed: {Groups} groups, output={Output}", groupCount, PathHelper.SanitizeForLog(finalPath));

            return ExportResultBuilder.FromSingleFile(finalPath);
        }

        return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
    }

    /// <summary>Сортирует печатанные модели листов в порядке Project Browser через SheetSortingService.</summary>
    private static List<SheetModel> OrderByBrowser(Document doc, List<SheetModel> printed)
    {
        // Печатанные листы уже отфильтрованы от placeholder в SheetModelHelper.GetBrowserVisibleSheets.
        Dictionary<ElementId, SheetModel> sheetByViewId = printed.ToDictionary(sheet => sheet.SheetId);

        List<ViewSheet> viewSheets = printed
            .Select(sheet => doc.GetElement(sheet.SheetId))
            .OfType<ViewSheet>()
            .ToList();

        IEnumerable<ViewSheet> orderedViews = doc.GetOrderedSheets(viewSheets, excludePlaceholders: false);

        return orderedViews.Select(view => sheetByViewId[view.Id]).ToList();
    }

    protected override string GetExportDirectory(ExportRequest request) =>
        Path.Combine(request.BaseExportDirectory, FolderName);
}
