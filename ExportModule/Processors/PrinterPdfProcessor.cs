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

/// <summary>PDF-экспорт через виртуальный принтер с группировкой по формату.</summary>
public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService sheetExportService, PaperSizeManager paperSizeManager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;
    private const string FileExtension = ".pdf";

    /// <summary>Доступен, если установлен хотя бы один виртуальный принтер.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.AnyPrinterInstalled();

    protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        // ── Инвариант «один процесс = один принтер» ──────────────────────────
        // Весь экспорт печатает на ОДНОМ забронированном принтере (printerName).
        // Бронирование: VirtualPrinterQueue.TryAcquire возвращает принтер с захваченным
        // named Mutex, эксклюзивным для этого процесса до Dispose. Имя printerName
        // пробрасывается во ВСЕ вызовы, меняющие PrintManager, чтобы каждый Apply()
        // проверялся guard'ом ApplyWithInvariant и при расхождении возвращал
        // забронированный принтер. Никакой код в этом методе не должен вызывать
        // SelectNewPrintDriver/Apply без последующей проверки PrinterName == printerName.
        // Нарушение → 'PDF not produced' (формат бумаги создан под printerName, а Revit
        // печатает на чужом драйвере из InSession).

        // Уникальная папка прогона изолирует temp-файлы от параллельных процессов Revit:
        // один GUID на весь экспорт (не на каждый лист). Имя листа + GUID папки
        // гарантируют уникальность без отдельного счётчика.
        string tempPath = Path.Combine(Path.GetTempPath(), "RevitBIMFusion",
            $"{request.RevitFileName}_{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempPath);

        logger.LogInformation("PDF export TempPath: {TempPath}", PathNormalizer.SanitizeForLog(tempPath));

        using var queue = VirtualPrinterQueue.TryAcquire(out string failureReason);

        if (queue is null)
        {
            return ExportResult.Failure(failureReason);
        }

        List<SheetModel> printed = [];
        var errors = new ErrorCollector();

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.VirtualPrinterName;

        // Выбор драйвера сбрасывает InSession, поэтому выполняется первым.
        SetupPrintManager(doc, printer, tempPath);

        PrintSettingsManager.SetColorMode(doc, request.IsColorEnabled, printerName);

        IReadOnlyList<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                PrintFormatGroup(doc, printerName, group, request, tempPath, printed, errors);
            }

            // Merge внутри try — temp-файлы ещё нужны. Папка удаляется целиком в finally.
            return MergeAndReturn(doc, request.ExportDirectory, sheets.Count, groups.Count, printed, request.RevitFileName, errors);
        }
        finally
        {
            printer.ResetToDefaults();
            try
            { Directory.Delete(tempPath, recursive: true); }
            catch (IOException ex) { logger.LogWarning(ex, "Temp dir not deleted: {Dir}", tempPath); }
        }
    }

    private void SetupPrintManager(Document doc, VirtualPrinterBase printer, string tempPath)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempPath);

        // Подтверждение: драйвер реально выбран в PrintManager Revit, печать в файл включена.
        logger.LogInformation("PrintManager ready: driver={Driver}, PrintToFile={PrintToFile}",
            printManager.PrinterName, printManager.PrintToFile);
    }

    private void PrintFormatGroup(Document doc, string printerName, SheetFormatGroup group, ExportRequest request, string tempPath, List<SheetModel> printed, ErrorCollector errors)
    {
        // Убедиться, что PaperSize существует для данного формата
        if (paperSizeManager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            // Ошибка настройки печати должна прервать экспорт.
            PrintSettingsManager.SetupPrintSetting(doc, group, paperSize!, printerName);

            // Напечатать все листы группы
            SheetExportBatchResult result = sheetExportService.ExportSheets(group.Sheets,
                sheet => TryPrintSingleSheet(sheet, doc, tempPath, printed));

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

    private bool TryPrintSingleSheet(SheetModel sheet, Document doc, string tempPath, List<SheetModel> printed)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            // Молчаливый false давал в отчёте только «export returned false» без причины.
            // Типичный сценарий: лист удалён между построением списка и печатью.
            logger.LogWarning("Sheet {SheetNumber} ({SheetName}): ElementId {Id} is not a ViewSheet (deleted?)",
                sheet.SheetNumber, sheet.SheetName, sheet.ElementId);
            return false;
        }

        // ── Подрезка viewport'ов под штамп + очистка мусора ─────────
        logger.LogInformation("Sheet {Number} ({Name}): cropping viewports to titleblock...",
            sheet.SheetNumber, sheet.SheetName);

        Action? restoreCrops = TitleBlockHelper.CropViewportsToTitleblock(doc, viewSheet, logger);
        TitleBlockHelper.HideElementsOutsideTitleblock(doc, viewSheet, logger);

        try
        {
            string safeNumber = PathNormalizer.GetAsciiSafeFileName(sheet.SheetNumber);
            string safeName = PathNormalizer.GetAsciiSafeFileName(sheet.SheetName);

            // В журнал пишутся только общая папка и ошибки листов. Папка прогона уникальна
            // (GUID в ExportCore), поэтому простой номер + имя листа достаточны без счётчика.
            string tempFile = Path.Combine(tempPath, $"{safeNumber}_{safeName}.pdf");

            PrintManager printManager = doc.PrintManager;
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
        finally
        {
            restoreCrops?.Invoke();
        }
    }

    private ExportResult MergeAndReturn(Document doc, string exportDir, int totalSheetCount, int groupCount, List<SheetModel> printed, string revitFileName, ErrorCollector errors)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure($"No sheets printed. {errors.ToStringWithSummary("All groups failed")}");
        }

        // Сортировать по порядку из Project Browser перед merge
        List<SheetModel> ordered = SheetModelHelper.OrderByBrowser(doc, printed);

        string finalPath = Path.Combine(exportDir, $"{revitFileName}{FileExtension}");

        bool merged = PdfMerger.Combine(ordered, finalPath, logger, out PdfMerger.MergeOutcome outcome);

        // Единый отчёт: Printed X/Total, Merged Y/X into Pages — логируется ВСЕГДА,
        // даже при ошибке, чтобы по логу было видно, где произошла потеря листов.
        logger.LogInformation("PDF export summary: Printed {Printed}/{Total} sheets, Merged {Merged}/{Printed} sheets into {Pages} pages",
            printed.Count, totalSheetCount, outcome.MergedSheets, printed.Count, outcome.TotalPages);

        // Полный отказ merge: ни одной страницы не записано.
        if (!merged || !outcome.HasOutput)
        {
            return ExportResult.Failure(
                $"PDF merge failed: printed {printed.Count}/{totalSheetCount} sheets, but merge produced 0 pages. "
                + errors.ToStringWithSummary("Merge failed"));
        }

        // Условие ошибки: слито меньше, чем заказано. Покрывает оба сценария потери:
        // (1) листы не напечатались (printed < total) и (2) напечатались, но не слились
        // (outcome.MergedSheets < printed.Count). Раньше (2) детектировалось, а (1) — нет:
        // успешный merge 5 листов из 44 заказанных молча отдавал неполный PDF.
        if (outcome.MergedSheets < totalSheetCount)
        {
            int missingFromPrint = totalSheetCount - printed.Count;
            int droppedDuringMerge = printed.Count - outcome.MergedSheets;

            return ExportResult.Failure(
                $"Printed {printed.Count}/{totalSheetCount} sheets ({missingFromPrint} failed during print), "
                + $"merged {outcome.MergedSheets}/{printed.Count} into final PDF ({droppedDuringMerge} dropped during merge). "
                + "Output is incomplete. "
                + errors.ToStringWithSummary("Incomplete export"));
        }

        logger.LogInformation("PDF export completed: {Groups} groups, output={Output}", groupCount, PathNormalizer.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath);
    }
}
