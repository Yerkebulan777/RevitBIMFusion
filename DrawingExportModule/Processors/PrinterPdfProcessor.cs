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
    private sealed record PdfPrintBatch(
        UIDocument UiDoc,
        string PrinterName,
        string TempDir,
        bool IsColorEnabled,
        Dictionary<ElementId, PdfAlbumSheet> Printed);

    private const double PointsPerFoot = 72.0 * 12.0;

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
                var batch = new PdfPrintBatch(
                    uidoc,
                    printer.VirtualPrinterName,
                    tempDir,
                    request.IsColorEnabled,
                    new Dictionary<ElementId, PdfAlbumSheet>(sheets.Count));

                foreach (SheetFormatGroup group in groups)
                {
                    error = TryPrintFormatGroup(batch, group);
                    if (error is not null)
                    {
                        break;
                    }
                }

                int completedCount = 0;
                foreach (SheetModel sheet in sheets)
                {
                    if (IsSheetPrinted(sheet.ElementId, batch))
                    {
                        completedCount++;
                    }
                }

                if (error is not null || completedCount != sheets.Count)
                {
                    return ExportResult.Failure(
                        SheetExportService.BuildIncompleteBatchMessage(
                            new BatchFailureSpec(
                                "Сбой печати PDF",
                                "напечатано",
                                "merge не выполняется"),
                            completedCount,
                            sheets.Count,
                            details: BuildMissingSheetsDetails(sheets, batch),
                            error: error));
                }

                PdfAlbumSheet[] ordered = new PdfAlbumSheet[sheets.Count];
                int index = 0;
                foreach (SheetModel sheet in sheets)
                {
                    ordered[index++] = batch.Printed[sheet.ElementId];
                }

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


    private string? TryPrintFormatGroup(PdfPrintBatch batch, SheetFormatGroup group)
    {
        if (!manager.GetOrCreatePaperSize(batch.PrinterName, group, out SysPaperSize? paperSize))
        {
            logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
            return $"Format {group.Format.Name}: paper size unavailable.";
        }

        Document doc = batch.UiDoc.Document;
        PrintSetting baseSetting = PrintSettingsManager.SetupPrintSetting(doc, group.Orientation, paperSize!, batch.PrinterName, batch.IsColorEnabled);
        PrintSetting? overlaySetting = null;

        void SelectOverlay()
        {
            if (overlaySetting is null)
            {
                overlaySetting = PrintSettingsManager.SetupPrintSetting(doc, group.Orientation, paperSize!, batch.PrinterName, isColorEnabled: true);
            }
            else
            {
                PrintSettingsManager.SelectPrintSetting(doc, overlaySetting, batch.PrinterName);
            }
        }

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet =>
        {
            if (overlaySetting is not null)
            {
                PrintSettingsManager.SelectPrintSetting(doc, baseSetting, batch.PrinterName);
            }

            return TryPrintSingleSheet(sheet, batch, batch.IsColorEnabled ? null : SelectOverlay);
        });

        return result.Error is null ? null : $"Format {group.Format.Name}: {result.Error}";
    }

    private bool TryPrintSingleSheet(SheetModel sheet, PdfPrintBatch batch, Action? selectOverlay)
    {
        Document doc = batch.UiDoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        long sheetId = ElementIdHelper.GetRaw(sheet.ElementId);
        string tempFile = Path.Combine(batch.TempDir, $"sheet-{sheetId}.pdf");

        // The base pass keeps the title block: bookmarks and the overlay offset assume the page starts at its corner.
        SheetPrintOutcome outcome = PrintAndWait(viewSheet, ref tempFile,
            path => SheetPrintHelper.PrintSheetToFile(batch.UiDoc, viewSheet, path, logger));
        if (!outcome.Success)
        {
            return false;
        }

        PdfAlbumSheet baseSheet = PdfSheetContents.Collect(viewSheet, tempFile, outcome.HiddenIds);
        if (selectOverlay is null)
        {
            batch.Printed[sheet.ElementId] = baseSheet;
            return true;
        }

        selectOverlay();
        string overlayFile = Path.Combine(batch.TempDir, $"sheet-{sheetId}-tb.pdf");
        return TryPrintTitleBlockOverlay(viewSheet, baseSheet, outcome.Origin, overlayFile, batch);
    }

    private bool TryPrintTitleBlockOverlay(ViewSheet sheet, PdfAlbumSheet baseSheet, (double U, double V)? origin, string overlayFile, PdfPrintBatch batch)
    {
        SheetPrintOutcome outcome = PrintAndWait(sheet, ref overlayFile,
            path => SheetPrintHelper.PrintPreparedTitleBlockToFile(sheet, path, logger));
        if (!outcome.Success)
        {
            return false;
        }

        double offsetXPt = 0;
        double offsetYPt = 0;
        if (outcome.Origin is { } overlayOrigin && origin is { } baseOrigin)
        {
            offsetXPt = (overlayOrigin.U - baseOrigin.U) * PointsPerFoot;
            offsetYPt = (overlayOrigin.V - baseOrigin.V) * PointsPerFoot;
            if (Math.Abs(offsetXPt) > 0.01 || Math.Abs(offsetYPt) > 0.01)
            {
                logger.LogDebug("Sheet {SheetNumber}: overlay origin offset dx={Dx:0.##}pt, dy={Dy:0.##}pt", sheet.SheetNumber, offsetXPt, offsetYPt);
            }
        }

        batch.Printed[sheet.Id] = baseSheet with
        {
            OverlayPath = overlayFile,
            OverlayOffsetXPt = offsetXPt,
            OverlayOffsetYPt = offsetYPt,
        };
        return true;
    }


    private SheetPrintOutcome PrintAndWait(ViewSheet sheet, ref string filePath, Func<string, SheetPrintOutcome> print)
    {
        const int pdfTimeoutMs = 300_000;
        SheetPrintOutcome first = print(filePath);
        if (!first.Success || FileValidator.VerifyFileWithRetry(filePath, logger, pdfTimeoutMs))
        {
            return first;
        }

        string retryPath = Path.ChangeExtension(filePath, "retry.pdf");
        logger.LogWarning("Sheet {SheetNumber}: PDF24 output timed out for {File}. Retrying as {RetryFile}",
            sheet.SheetNumber, filePath, retryPath);
        SheetPrintOutcome retry = print(retryPath);
        if (retry.Success && FileValidator.VerifyFileWithRetry(retryPath, logger, pdfTimeoutMs))
        {
            filePath = retryPath;
            return retry;
        }

        // The first job may have finished while the retry was in the print queue.
        if (File.Exists(filePath) && FileValidator.VerifyFileWithRetry(filePath, logger, pdfTimeoutMs))
        {
            return first;
        }

        throw new IOException($"PDF24: файл {Path.GetFileName(filePath)} не был готов вовремя, повторная печать листа {sheet.SheetNumber} не удалась.");
    }

    private ExportResult MergeAndReturn(ExportRequest request, IReadOnlyList<PdfAlbumSheet> ordered)
    {
        string finalPath = request.OutputFilePath!;

        LogMergeOrder(ordered);

        PdfMergeResult result = PdfFilesMerger.Combine(ordered, finalPath, logger);
        if (result.Success)
        {
            logger.LogInformation("PDF done: {Merged}/{Total} sheets", result.MergedSheets, ordered.Count);
            return ExportResult.Success(finalPath);
        }

        string reason = string.IsNullOrWhiteSpace(result.FailureReason) ? "Слияние не удалось" : result.FailureReason!;
        return ExportResult.Failure($"Сбой слияния PDF — напечатано {ordered.Count} из {ordered.Count}, слито {result.MergedSheets}: {reason}");
    }


    private static bool IsSheetPrinted(ElementId sheetId, PdfPrintBatch batch) =>
        batch.Printed.TryGetValue(sheetId, out PdfAlbumSheet? albumSheet)
        && (batch.IsColorEnabled || !string.IsNullOrWhiteSpace(albumSheet.OverlayPath));

    private static string BuildMissingSheetsDetails(IReadOnlyCollection<SheetModel> sheets, PdfPrintBatch batch)
    {
        List<string> missing = [.. sheets.Where(sheet => !IsSheetPrinted(sheet.ElementId, batch)).Select(sheet => sheet.SheetNumber)];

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
