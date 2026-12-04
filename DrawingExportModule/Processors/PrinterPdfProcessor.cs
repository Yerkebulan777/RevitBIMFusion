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

    private readonly Pdf24SheetPrinter _sheetPrinter = new(logger);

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
                PrintSettingsHelper.SelectPrinterForFile(uidoc.Document, printer.VirtualPrinterName, logger);
                printer.Initialize(tempDir);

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
                    if (batch.Printed.ContainsKey(sheet.ElementId))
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
                PrintSettingsHelper.SelectSetting(doc, overlaySetting, batch.PrinterName, logger);
            }
        }

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet =>
        {
            if (overlaySetting is not null)
            {
                PrintSettingsHelper.SelectSetting(doc, baseSetting, batch.PrinterName, logger);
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
        string basePath = Path.Combine(batch.TempDir, $"sheet-{sheetId}.pdf");
        PdfAlbumSheet? printed = _sheetPrinter.Print(
            viewSheet.SheetNumber,
            basePath,
            path => SheetPrintHelper.PrintSheetToFile(batch.UiDoc, viewSheet, path, logger),
            (path, outcome) => PdfSheetContents.Collect(viewSheet, path, outcome.HiddenIds),
            selectOverlay is null ? null : (selectOverlay, path => SheetPrintHelper.PrintPreparedTitleBlockToFile(viewSheet, path, logger)));
        if (printed is null)
        {
            return false;
        }

        batch.Printed[sheet.ElementId] = printed;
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


    private static string BuildMissingSheetsDetails(IReadOnlyCollection<SheetModel> sheets, PdfPrintBatch batch)
    {
        List<string> missing = [.. sheets.Where(sheet => !batch.Printed.ContainsKey(sheet.ElementId)).Select(sheet => sheet.SheetNumber)];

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
