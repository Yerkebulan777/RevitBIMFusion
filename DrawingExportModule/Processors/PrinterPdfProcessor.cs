using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using DrawingExportModule.Infrastructure;
using DrawingExportModule.Infrastructure.Printers;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Hosting;
using RevitUtils.Models;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace DrawingExportModule.Processors;

public sealed class PrinterPdfProcessor(ILogger<PrinterPdfProcessor> logger, SheetExportService service, PaperSizeManager manager) : SheetProcessorBase(logger)
{
    public override ExportType Type => ExportType.Pdf;


    protected override ExportResult ExportCore(UIDocument uidoc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request)
    {
        if (!AssemblyResolver.TryLoadBundled(PdfFilesMerger.AssemblyNames, out string? stackFailure))
        {
            logger.LogError("PDF assemblies: {Failure}", stackFailure);
            return ExportResult.Failure(stackFailure ?? "не загружена сборка itextsharp");
        }

        using var queue = VirtualPrinterQueue.TryAcquire(logger, request.StandardPrinterOnly, out string failureReason);

        if (queue is not null)
        {
            string? error = null;

            Pdf24VirtualPrinter printer = queue.Printer;

            string tempDir = DirectoryLocator.CreateTempDirectory();
            PrintManagerState? printSettings = PrintManagerState.TryCapture(uidoc.Document, logger);

            try
            {
                SetupPrintManager(uidoc.Document, printer, tempDir);

                logger.LogInformation("PDF temp: {TempDir}", tempDir);

                IReadOnlyCollection<SheetFormatGroup> groups = SheetFormatGrouper.Group(sheets, logger);
                Dictionary<ElementId, PdfAlbumSheet> printed = new(sheets.Count);

                foreach (SheetFormatGroup group in groups)
                {
                    error = TryPrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, printed);
                    if (error is not null)
                    {
                        break;
                    }
                }

                if (printed.Count != sheets.Count)
                {
                    return ExportResult.Failure(
                        SheetExportService.BuildIncompleteBatchMessage(
                            new BatchFailureSpec(
                                "Сбой печати PDF",
                                "напечатано",
                                "merge не выполняется"),
                            printed.Count,
                            sheets.Count,
                            details: BuildMissingSheetsDetails(sheets, printed),
                            error: error));
                }
                PdfAlbumSheet[] ordered = [.. sheets.Select(sheet => printed[sheet.ElementId])];
                return MergeAndReturn(request, ordered);
            }
            finally
            {
                printSettings?.Restore(uidoc.Document, logger);
                PrintSettingsManager.DeleteExportSettings(uidoc.Document);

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


    private static void SetupPrintManager(Document doc, Pdf24VirtualPrinter printer, string tempDir)
    {
        PrintManager printManager = doc.PrintManager;

        PrintSettingsManager.EnsureSelected(printManager, printer.VirtualPrinterName);

        printManager.PrintToFile = true;

        printer.Initialize(tempDir);
    }


    private string? TryPrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, Dictionary<ElementId, PdfAlbumSheet> printed)
    {
        if (!manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
            return $"Format {group.Format.Name}: paper size unavailable.";
        }

        // Всегда печатаем в цвете: для STR виды обесцвечиваются при сборке PDF, чтобы штамп и подписи оставались цветными.
        PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, isColorEnabled: true);

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath, printed));

        return result.Error is null ? null : $"Format {group.Format.Name}: 1 error(s): {result.Error}";
    }


    private bool TryPrintSingleSheet(
        SheetModel sheet, UIDocument uidoc, string tempDir, Dictionary<ElementId, PdfAlbumSheet> printed)
    {
        Document doc = uidoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        long sheetId = ElementIdHelper.GetRaw(sheet.ElementId);
        string tempFileName = $"sheet-{sheetId}.pdf";
        string tempFile = Path.Combine(tempDir, tempFileName);

        if (!SheetPrintHelper.TryPrintSheetToFile(uidoc, viewSheet, tempFile, out IReadOnlyList<ElementId> hiddenIds, logger))
        {
            return false;
        }

        if (!FileValidator.VerifyFileWithRetry(tempFile, logger))
        {
            return false;
        }

        printed.Add(sheet.ElementId, PdfSheetContents.Collect(viewSheet, tempFile, hiddenIds));
        return true;
    }


    private ExportResult MergeAndReturn(ExportRequest request, IReadOnlyList<PdfAlbumSheet> ordered)
    {
        string finalPath = request.OutputFilePath!;

        LogMergeOrder(ordered);

        PdfColorMode colorMode = request.IsColorEnabled
            ? PdfColorMode.FullColor
            : PdfColorMode.GrayscaleWithColorTitleBlock;
        PdfMergeOptions mergeOptions = new(colorMode, PdfJpegGrayscaleDecoder.TryDecode);
        PdfMergeResult result = PdfFilesMerger.Combine(ordered, finalPath, logger, mergeOptions);
        if (result.Success)
        {
            logger.LogInformation("PDF done: {Merged}/{Total} sheets", result.MergedSheets, ordered.Count);
            return ExportResult.Success(finalPath);
        }

        string reason = string.IsNullOrWhiteSpace(result.FailureReason) ? "Слияние не удалось" : result.FailureReason!;
        return ExportResult.Failure($"Сбой слияния PDF — напечатано {ordered.Count} из {ordered.Count}, слито {result.MergedSheets}: {reason}");
    }


    private static string BuildMissingSheetsDetails(
        IReadOnlyCollection<SheetModel> sheets, IReadOnlyDictionary<ElementId, PdfAlbumSheet> printed)
    {
        List<string> missing = [.. sheets.Where(sheet => !printed.ContainsKey(sheet.ElementId)).Select(sheet => sheet.SheetNumber)];

        const int maxListed = 30;
        string list = missing.Count <= maxListed
            ? string.Join(", ", missing)
            : string.Join(", ", missing.Take(maxListed)) + $" и ещё {missing.Count - maxListed}";
        return $" Не напечатаны: {list}.";
    }


    private void LogMergeOrder(IReadOnlyList<PdfAlbumSheet> ordered)
    {
        string detail = string.Join(Environment.NewLine, ordered.Select((sheet, i) =>
            $"[{i + 1}/{ordered.Count}] Sheet {sheet.Number}"));

        logger.LogInformation("PDF merge order ({Count} sheets, Project Browser): {Detail}", ordered.Count, detail);
    }
}
