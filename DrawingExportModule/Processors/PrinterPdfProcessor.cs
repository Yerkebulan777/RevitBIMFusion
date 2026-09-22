using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using DrawingExportModule.Core;
using DrawingExportModule.Infrastructure;
using DrawingExportModule.Infrastructure.Printers;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Hosting;
using RevitUtils.Models;
using System.Text;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace DrawingExportModule.Processors;

/// <summary>PDF-экспорт через виртуальный принтер.</summary>
public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService service, PaperSizeManager manager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;


    protected override ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        // WHY: itextsharp резолвится только из папки add-in. Грузим до печати, иначе минуты
        // печати заканчиваются FileNotFound на склейке. Пока PDF нет — сборок в домене нет.
        if (!AssemblyResolver.TryLoadBundled(PdfFilesMerger.AssemblyNames, out string? stackFailure))
        {
            logger.LogError("PDF assemblies: {Failure}", stackFailure);
            return ExportResult.Failure(stackFailure ?? "не загружена сборка itextsharp");
        }

        using var queue = VirtualPrinterQueue.TryAcquire(logger, out string failureReason);

        if (queue is not null)
        {
            int errorCount = 0;
            var errors = new StringBuilder();

            VirtualPrinterBase printer = queue.Printer;

            string tempDir = DirectoryLocator.CreateTempDirectory();

            SetupPrintManager(uidoc.Document, printer, tempDir);

            logger.LogInformation("PDF temp: {TempDir}", tempDir);

            IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);

            try
            {
                foreach (SheetFormatGroup group in groups)
                {
                    // Первая ошибка группы — конец выполнения: остальные группы не печатаем, merge не вызываем.
                    if (!TryPrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, errors, ref errorCount, request))
                    {
                        break;
                    }
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

                // Инвариант контракта: нет частичного успеха — merge только при полном наборе листов.
                if (printed.Count != sheets.Count)
                {

                    // Инвариант контракта: нет частичного успеха — merge только при полном наборе листов.
                    return ExportResult.Failure(
                        SheetExportService.BuildIncompleteBatchMessage(
                            new BatchFailureSpec(
                                "Сбой печати PDF",
                                "напечатано",
                                "merge не выполняется"),
                            printed.Count,
                            sheets.Count,
                            details: BuildMissingSheetsDetails(sheets),
                            errors));
                }
                else
                {

                    // Инвариант контракта: нет частичного успеха — merge только при полном наборе листов.
                    return MergeAndReturn(request, printed, errors, errorCount, printed.Count, sheets.Count);
                }
            }
            finally
            {
                try
                {
                    printer.ResetToDefaults();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "PDF printer reset to defaults failed: {Printer}", printer.VirtualPrinterName);
                }

                _ = FileCleaner.TryDeleteDirectory(tempDir, logger);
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


    private bool TryPrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, StringBuilder errors, ref int errorCount, ExportRequest request)
    {
        if (!manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            SheetExportService.AppendError(errors, ref errorCount, "Format {0}: paper size unavailable.", group.Format.Name);
            logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
            return false;
        }

        PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, request.IsColorEnabled);

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath, request.SectionName));

        if (!result.IsFailed)
        {
            return true;
        }

        SheetExportService.AppendError(errors, ref errorCount, "Format {0}: {1} error(s): {2}", group.Format.Name, result.ErrorCount, result.Errors);
        return false;
    }


    private bool TryPrintSingleSheet(SheetModel sheet, UIDocument uidoc, string tempDir, string sectionName)
    {
        Document doc = uidoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        sheet.ExportName = StringHelper.BuildSheetExportName(sectionName, sheet.SheetNumber, sheet.SheetName);

        long sheetId = ElementIdHelper.GetRaw(sheet.ElementId);
        string tempFileName = $"sheet-{sheetId}.pdf";
        string tempFile = Path.Combine(tempDir, tempFileName);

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


    /// <summary>Порядок merge — важная диагностика; одна Log* запись.</summary>
    private void LogMergeOrder(IReadOnlyList<SheetModel> ordered)
    {
        string detail = string.Join(Environment.NewLine, ordered.Select((sheet, i) =>
            $"[{i + 1}/{ordered.Count}] Sheet {sheet.SheetNumber}"));

        logger.LogInformation("PDF merge order ({Count} sheets, Project Browser): {Detail}", ordered.Count, detail);
    }
}
