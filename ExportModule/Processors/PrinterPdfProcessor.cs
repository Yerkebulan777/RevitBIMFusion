using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Infrastructure;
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
/// <para>
/// Источник паттерна (группировка + per-group setup): <c>RevitBIMTool/Utils/ExportPDF/PrintHelper.cs</c>,
/// <c>PrintSettingsManager.cs</c>. Кастомные форматы создаются через WinSpool
/// <c>AddForm</c> (<see cref="CustomPaperSizeManager"/>).
/// </para>
/// </summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    DirectoryService directoryService,
    PrinterPdfConfig config,
    SheetExportService sheetExportService,
    PdfMerger pdfMerger,
    SheetFormatGrouper formatGrouper,
    PrintSettingsManager printSettingsManager,
    CustomPaperSizeManager paperSizeManager) : SheetProcessorBase(logger, directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>
    /// Кнопка доступна только если принтер реально установлен в Windows.
    /// </summary>
    public override bool CanExport(UIDocument uidoc) =>
        CustomPaperSizeManager.IsPrinterInstalled(config.PrinterName);

    protected override string GetExportDirectory(ExportRequest request) =>
        Path.Combine(request.BaseExportDirectory, FolderName);

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        logger.LogInformation(
            "Starting PDF printer export for {FileName}, {SheetCount} sheets, printer: {Printer}",
            request.RevitFileName, sheets.Count, config.PrinterName);

        PrintManager printManager = ConfigurePrinter(doc);
        IReadOnlyList<SheetFormatGroup> groups = formatGrouper.Group(sheets, config.SheetSizeTolerance);

        ErrorCollector errors = new();
        List<(SheetModel Sheet, string TempFilePath)> printed = [];

        try
        {
            PrintAllGroups(doc, printManager, groups, request.RevitFileName, config.TempDirectory, errors, printed);
        }
        finally
        {
            printSettingsManager.RestoreDefaultSettings(doc, config.PrinterName);
        }

        return FinalizeExport(exportDir, request, sheets, printed, groups.Count, errors);
    }

    /// <summary>
    /// Выбирает драйвер принтера (если нужно) и включает режим печати в файл.
    /// </summary>
    private PrintManager ConfigurePrinter(Document doc)
    {
        PrintManager printManager = doc.PrintManager;

        if (!string.IsNullOrEmpty(config.PrinterName)
            && !printManager.PrinterName.Equals(config.PrinterName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(config.PrinterName);
        }

        printManager.PrintToFile = true;
        return printManager;
    }

    /// <summary>
    /// Итерирует по группам форматов и печатает листы каждой группы.
    /// Накапливает ошибки в <paramref name="errors"/> и успешные результаты в <paramref name="printed"/>.
    /// </summary>
    private void PrintAllGroups(
        Document doc,
        PrintManager printManager,
        IReadOnlyList<SheetFormatGroup> groups,
        string revitFileName,
        string? tempDir,
        ErrorCollector errors,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        string effectiveTempDir = tempDir ?? Path.GetTempPath();

        foreach (SheetFormatGroup group in groups)
        {
            LogGroupStart(group);

            SysPaperSize? paperSize = ResolvePaperSize(group);
            if (!ApplyGroupSettings(doc, printManager, group, paperSize, errors))
            {
                continue;
            }

            PrintGroupSheets(
                doc, printManager, group, revitFileName, effectiveTempDir, errors, printed);
        }
    }

    private void LogGroupStart(SheetFormatGroup group) =>
        logger.LogInformation(
            "Processing format group: {Format} ({Min}x{Max}mm, orientation={Orientation}, {SheetCount} sheets)",
            group.FormatName, group.MinSideMm, group.MaxSideMm, group.Orientation, group.Sheets.Count);

    /// <summary>
    /// Применяет per-group настройки <see cref="PrintParameters"/> (PaperSize, Orientation, ColorDepth).
    /// Возвращает <c>false</c> если настройка не удалась (paperSize = null).
    /// </summary>
    private bool ApplyGroupSettings(
        Document doc,
        PrintManager printManager,
        SheetFormatGroup group,
        SysPaperSize? paperSize,
        ErrorCollector errors)
    {
        bool setupOk = printSettingsManager.SetupPrintSetting(
            doc, config.PrinterName, group.FormatName,
            group.Orientation, group.IsColorEnabled, paperSize);

        if (setupOk)
        {
            return true;
        }

        errors.AddError("Failed to setup print setting for {Format}", group.FormatName);
        logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
        return false;
    }

    /// <summary>
    /// Печатает все листы группы через <see cref="SheetExportService.ExportSheets"/>.
    /// Ошибки per-sheet накапливаются в <paramref name="errors"/> (с префиксом формата).
    /// </summary>
    private void PrintGroupSheets(
        Document doc,
        PrintManager printManager,
        SheetFormatGroup group,
        string revitFileName,
        string tempDir,
        ErrorCollector errors,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        SheetExportBatchResult groupResult = sheetExportService.ExportSheets(
            group.Sheets,
            sheet => TryPrintSheet(doc, sheet, revitFileName, tempDir, printManager, printed),
            stopOnFirstError: !config.ContinueOnError);

        if (groupResult.Errors.HasErrors)
        {
            errors.AddError(
                "Format {Format}: {ErrorCount} error(s): {Details}",
                group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
        }
    }

    /// <summary>
    /// Возвращает <see cref="SysPaperSize"/> для группы через <see cref="CustomPaperSizeManager.GetOrCreatePaperSize"/>.
    /// Возвращает <c>null</c>, если формат недоступен — тогда группа пропускается.
    /// </summary>
    private SysPaperSize? ResolvePaperSize(SheetFormatGroup group)
    {
        _ = paperSizeManager.GetOrCreatePaperSize(
            config.PrinterName, group.MinSideMm, group.MaxSideMm, out SysPaperSize? paperSize);
        return paperSize;
    }

    /// <summary>
    /// Печатает один лист: <c>SubmitPrint</c> + bounded retry проверки файла.
    /// При успехе добавляет пару в <paramref name="printed"/>.
    /// </summary>
    private bool TryPrintSheet(
        Document doc,
        SheetModel sheet,
        string revitFileName,
        string tempDir,
        PrintManager printManager,
        List<(SheetModel Sheet, string TempFilePath)> printed)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            return false;
        }

        string tempFile = BuildTempFilePath(tempDir, revitFileName, sheet.SheetNumber);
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
                sheet.SheetNumber, config.PrinterName);
            return false;
        }
    }

    private static string BuildTempFilePath(string tempDir, string revitFileName, string sheetNumber)
    {
        string safeNumber = PathHelper.GetSafeFileName(sheetNumber);
        return Path.Combine(tempDir, $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");
    }

    /// <summary>
    /// Финализация экспорта: сортировка → merge → cleanup → построение <see cref="ExportResult"/>.
    /// </summary>
    private ExportResult FinalizeExport(
        string exportDir,
        ExportRequest request,
        List<SheetModel> sheets,
        List<(SheetModel Sheet, string TempFilePath)> printed,
        int groupCount,
        ErrorCollector errors)
    {
        if (printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: errors.Count);
        }

        List<(SheetModel Sheet, string TempFilePath)> ordered = OrderBySheetNumber(printed);
        string finalPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");
        bool merged = pdfMerger.Combine(ordered, finalPath);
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

    private static List<(SheetModel Sheet, string TempFilePath)> OrderBySheetNumber(
        List<(SheetModel Sheet, string TempFilePath)> printed) =>
        [.. printed.OrderBy(x => x.Sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)];
}
