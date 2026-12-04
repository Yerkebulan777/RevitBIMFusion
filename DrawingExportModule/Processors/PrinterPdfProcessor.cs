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

        PrintSettingsManager.SetupPrintSetting(batch.UiDoc.Document, group.Orientation, paperSize!, batch.PrinterName, batch.IsColorEnabled);

        Dictionary<ElementId, (double U, double V)>? baseOrigins = batch.IsColorEnabled ? null : new(group.Sheets.Count);
        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, batch, baseOrigins));
        if (result.Error is not null)
        {
            return $"Format {group.Format.Name}: 1 error(s): {result.Error}";
        }

        if (baseOrigins is not null)
        {
            PrintSettingsManager.SetupPrintSetting(batch.UiDoc.Document, group.Orientation, paperSize!, batch.PrinterName, isColorEnabled: true);

            SheetExportBatchResult overlayResult = service.ExportSheets(group.Sheets, sheet => TryPrintTitleBlockOverlay(sheet, batch, baseOrigins));
            if (overlayResult.Error is not null)
            {
                return $"Format {group.Format.Name} (title block): 1 error(s): {overlayResult.Error}";
            }
        }

        return null;
    }

    private bool TryPrintSingleSheet(SheetModel sheet, PdfPrintBatch batch, Dictionary<ElementId, (double U, double V)>? baseOrigins)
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
        SheetPrintOutcome outcome = SheetPrintHelper.PrintSheetToFile(batch.UiDoc, viewSheet, tempFile, logger);
        if (!outcome.Success || !FileValidator.VerifyFileWithRetry(tempFile, logger))
        {
            return false;
        }

        batch.Printed[sheet.ElementId] = PdfSheetContents.Collect(viewSheet, tempFile, outcome.HiddenIds);
        if (baseOrigins is not null && outcome.Origin is { } origin)
        {
            baseOrigins[sheet.ElementId] = origin;
        }

        return true;
    }

    private bool TryPrintTitleBlockOverlay(SheetModel sheet, PdfPrintBatch batch, Dictionary<ElementId, (double U, double V)> baseOrigins)
    {
        Document doc = batch.UiDoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        if (!batch.Printed.TryGetValue(sheet.ElementId, out PdfAlbumSheet? baseSheet))
        {
            logger.LogWarning("Sheet {SheetNumber}: base pass missing before title block overlay", sheet.SheetNumber);
            return false;
        }

        long sheetId = ElementIdHelper.GetRaw(sheet.ElementId);
        string overlayFile = Path.Combine(batch.TempDir, $"sheet-{sheetId}-tb.pdf");

        SheetPrintOutcome outcome = SheetPrintHelper.PrintTitleBlockToFile(batch.UiDoc, viewSheet, overlayFile, logger);
        if (!outcome.Success || !FileValidator.VerifyFileWithRetry(overlayFile, logger))
        {
            return false;
        }

        double offsetXPt = 0;
        double offsetYPt = 0;
        if (outcome.Origin is { } overlayOrigin && baseOrigins.TryGetValue(sheet.ElementId, out (double U, double V) baseOrigin))
        {
            offsetXPt = (overlayOrigin.U - baseOrigin.U) * PointsPerFoot;
            offsetYPt = (overlayOrigin.V - baseOrigin.V) * PointsPerFoot;
            if (Math.Abs(offsetXPt) > 0.01 || Math.Abs(offsetYPt) > 0.01)
            {
                logger.LogDebug("Sheet {SheetNumber}: overlay origin offset dx={Dx:0.##}pt, dy={Dy:0.##}pt", sheet.SheetNumber, offsetXPt, offsetYPt);
            }
        }

        batch.Printed[sheet.ElementId] = baseSheet with
        {
            OverlayPath = overlayFile,
            OverlayOffsetXPt = offsetXPt,
            OverlayOffsetYPt = offsetYPt,
        };
        return true;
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
