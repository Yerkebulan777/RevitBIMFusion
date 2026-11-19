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

                foreach (SheetFormatGroup group in groups)
                {
                    error = TryPrintFormatGroup(uidoc, printer.VirtualPrinterName, group, tempDir, request);
                    if (error is not null)
                    {
                        break;
                    }
                }

                var printed = sheets.Where(s => s.TempFilePath is not null).ToList();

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
                            details: BuildMissingSheetsDetails(sheets),
                            error: error));
                }
                return MergeAndReturn(request, printed);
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


    private string? TryPrintFormatGroup(UIDocument uidoc, string printerName, SheetFormatGroup group, string tempPath, ExportRequest request)
    {
        if (!manager.GetOrCreatePaperSize(printerName, group, out SysPaperSize? paperSize))
        {
            logger.LogWarning("Format {Format}: paper size unavailable", group.Format.Name);
            return $"Format {group.Format.Name}: paper size unavailable.";
        }

        PrintSettingsManager.SetupPrintSetting(uidoc.Document, group.Orientation, paperSize!, printerName, request.IsColorEnabled);

        SheetExportBatchResult result = service.ExportSheets(group.Sheets, sheet => TryPrintSingleSheet(sheet, uidoc, tempPath, request.SectionName));

        return result.Error is null ? null : $"Format {group.Format.Name}: 1 error(s): {result.Error}";
    }


    private bool TryPrintSingleSheet(SheetModel sheet, UIDocument uidoc, string tempDir, string sectionName)
    {
        Document doc = uidoc.Document;

        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            logger.LogWarning("Sheet {SheetNumber}: not found", sheet.SheetNumber);
            return false;
        }

        sheet.ExportName = StringHelper.BuildSheetExportName(viewSheet.ResolveSection(sectionName), sheet.SheetNumber, sheet.SheetName);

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


    private ExportResult MergeAndReturn(ExportRequest request, List<SheetModel> ordered)
    {
        string finalPath = request.OutputFilePath!;

        LogMergeOrder(ordered);

        if (PdfFilesMerger.TryCombine(ordered, finalPath, logger, out int mergedSheets, out string? mergeFailure))
        {
            logger.LogInformation("PDF done: {Merged}/{Total} sheets", mergedSheets, ordered.Count);
            return ExportResult.Success(finalPath);
        }

        string reason = string.IsNullOrWhiteSpace(mergeFailure) ? "Слияние не удалось" : mergeFailure!;
        return ExportResult.Failure($"Сбой слияния PDF — напечатано {ordered.Count} из {ordered.Count}, слито {mergedSheets}: {reason}");
    }


    private static string BuildMissingSheetsDetails(IReadOnlyCollection<SheetModel> sheets)
    {
        List<string> missing = [.. sheets.Where(s => s.TempFilePath is null).Select(s => s.SheetNumber)];

        const int maxListed = 30;
        string list = missing.Count <= maxListed
            ? string.Join(", ", missing)
            : string.Join(", ", missing.Take(maxListed)) + $" и ещё {missing.Count - maxListed}";
        return $" Не напечатаны: {list}.";
    }


    private void LogMergeOrder(IReadOnlyList<SheetModel> ordered)
    {
        string detail = string.Join(Environment.NewLine, ordered.Select((sheet, i) =>
            $"[{i + 1}/{ordered.Count}] Sheet {sheet.SheetNumber}"));

        logger.LogInformation("PDF merge order ({Count} sheets, Project Browser): {Detail}", ordered.Count, detail);
    }
}
