using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Infrastructure.Printers;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

using Path = System.IO.Path;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Processors;

/// <summary>
/// PDF-экспорт через виртуальный принтер. Группирует листы по физическому
/// формату (A4, A3, A2, A1, A0, Custom) и для каждой группы устанавливает
/// свой <c>PrintSetting</c> с правильным PaperSize + PageOrientation.
/// </summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    DirectoryService directoryService,
    SheetExportService sheetExportService,
    PrintSettingsManager printSettingsManager,
    CustomPaperSizeManager paperSizeManager) : SheetProcessorBase(logger, directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>Кнопка доступна только если хотя бы один виртуальный принтер установлен.</summary>
    public override bool CanExport(UIDocument uidoc) => VirtualPrinterQueue.All.Any(p => p.IsInstalled());

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        using var queue = VirtualPrinterQueue.TryAcquire(TimeSpan.FromMinutes(30));

        if (queue is null)
        {
            return ExportResult.Failure(
                "No virtual PDF printer available (PDF24/PDFCreator not installed or queue timeout)",
                sheetsCount: sheets.Count, errorsCount: 0);
        }

        VirtualPrinterBase printer = queue.Printer;
        string printerName = printer.PrinterName;

        logger.LogInformation("Starting PDF printer export {SheetCount} sheets, printer: {Printer}", sheets.Count, printerName);

        PrintManager printManager = doc.PrintManager;

        if (!printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }

        printManager.PrintToFile = true;

        string tempDir = Path.GetTempPath();
        string revitFileName = request.RevitFileName;
        ErrorCollector errors = new();
        List<(SheetModel Sheet, string TempFilePath)> printed = [];

        IReadOnlyList<SheetFormatGroup> groups = paperSizeManager.Group(sheets, printerName);

        printer.Initialize(tempDir);
        try
        {
            foreach (SheetFormatGroup group in groups)
            {
                if (paperSizeManager.GetOrCreatePaperSize(printerName, group.MinSideMm, group.MaxSideMm, out SysPaperSize? paperSize))
                {
                    if (!printSettingsManager.SetupPrintSetting(doc, printerName, group.FormatName, group.Orientation, group.IsColorEnabled, paperSize))
                    {
                        errors.AddError("Failed to setup print setting for {Format}", group.FormatName);
                        logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
                        continue;
                    }



                    SheetExportBatchResult groupResult = sheetExportService.ExportSheets(
                        group.Sheets,
                        sheet => TryPrintSheet(sheet, doc, printManager, tempDir, revitFileName, printerName, printed),
                        stopOnFirstError: request.StopOnFirstError);

                    if (groupResult.Errors.HasErrors)
                    {
                        errors.AddError("Format {Format}: {ErrorCount} error(s): {Details}", group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
                    }
                }
                else
                {
                    errors.AddError("Failed to find or create paper size for {Format} ({Min}x{Max}mm)", group.FormatName, group.MinSideMm, group.MaxSideMm);
                    logger.LogWarning(
                        "Skipping format group {Format} - paper size {Min}x{Max}mm is unavailable on printer {Printer}",
                        group.FormatName, group.MinSideMm, group.MaxSideMm, printerName);
                }
            }
        }
        finally
        {
            printer.Restore();
            printSettingsManager.RestoreDefaultSettings(doc, printerName);
        }

        return FinalizeExport(exportDir, sheets, groups.Count, printed, errors, revitFileName);
    }

    private bool TryPrintSheet(
        SheetModel sheet,
        Document doc,
        PrintManager printManager,
        string tempDir,
        string revitFileName,
        string printerName,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        if (doc.GetElement(sheet.ElementId) is ViewSheet viewSheet)
        {
            string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);
            string tempFile = Path.Combine(tempDir, $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");
            PathHelper.DeleteExistsFile(tempFile);

            try
            {
                printManager.PrintToFileName = tempFile;
                bool submitted = printManager.SubmitPrint(viewSheet);

                if (submitted && FileValidator.VerifyFileWithRetry(tempFile, logger))
                {
                    printed.Add((sheet, tempFile));
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "SubmitPrint failed for sheet {Sheet} (printer: {Printer})",
                    sheet.SheetNumber, printerName);
                return false;
            }
        }

        return false;
    }

    private ExportResult FinalizeExport(string exportDir, List<SheetModel> sheets, int groupCount, List<(SheetModel Sheet, string TempFilePath)> printed, ErrorCollector errors, string revitFileName)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: errors.Count);
        }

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

        long outputSizeBytes = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;

        logger.LogInformation(
            "PDF export completed across {GroupCount} format groups: {Output}",
            groupCount, PathHelper.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath, TimeSpan.Zero,
            sheetsCount: sheets.Count, outputSizeBytes: outputSizeBytes);
    }
}
