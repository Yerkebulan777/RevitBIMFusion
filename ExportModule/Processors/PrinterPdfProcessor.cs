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
    PrintSettingsManager printSettingsManager,
    CustomPaperSizeManager paperSizeManager) : SheetProcessorBase(logger, directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>
    /// Кнопка доступна только если принтер реально установлен в Windows.
    /// </summary>
    public override bool CanExport(UIDocument uidoc) => CustomPaperSizeManager.IsPrinterInstalled(config.PrinterName);

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    // Per-execution context. Set once in ExportCore and reused by helpers instead
    // of threading the same values through every method signature. See
    // Docs/Recommendations.md §3.4 for the rationale.
    private Document _doc = null!;
    private PrintManager _printManager = null!;
    private string _revitFileName = null!;
    private string _tempDir = null!;
    private ErrorCollector _errors = null!;
    private List<(SheetModel Sheet, string TempFilePath)> _printed = null!;

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        logger.LogInformation("Starting PDF printer export {SheetCount} sheets, printer: {Printer}", sheets.Count, config.PrinterName);

        _doc = doc;
        _printManager = ConfigurePrinter(doc);
        _revitFileName = request.RevitFileName;
        _tempDir = Path.GetTempPath();
        _errors = new ErrorCollector();
        _printed = [];

        IReadOnlyList<SheetFormatGroup> groups = paperSizeManager.Group(sheets);

        try
        {
            PrintAllGroups(groups);
        }
        finally
        {
            printSettingsManager.RestoreDefaultSettings(doc, config.PrinterName);
        }

        return FinalizeExport(exportDir, sheets, groups.Count);
    }

    /// <summary>
    /// Выбирает драйвер принтера (если нужно) и включает режим печати в файл.
    /// </summary>
    private PrintManager ConfigurePrinter(Document doc)
    {
        PrintManager printManager = doc.PrintManager;

        if (!string.IsNullOrEmpty(config.PrinterName) && !printManager.PrinterName.Equals(config.PrinterName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(config.PrinterName);
        }

        printManager.PrintToFile = true;
        return printManager;
    }

    /// <summary>
    /// Итерирует по группам форматов и печатает листы каждой группы.
    /// Использует per-execution context (см. <see cref="_doc"/>, <see cref="_printManager"/>,
    /// <see cref="_revitFileName"/>, <see cref="_tempDir"/>, <see cref="_errors"/>, <see cref="_printed"/>).
    /// </summary>
    private void PrintAllGroups(IReadOnlyList<SheetFormatGroup> groups)
    {
        foreach (SheetFormatGroup group in groups)
        {
            SysPaperSize? paperSize = ResolvePaperSize(group);

            if (!ApplyGroupSettings(group, paperSize))
            {
                continue;
            }

            PrintGroupSheets(group);
        }
    }

    /// <summary>
    /// Применяет per-group настройки <see cref="PrintParameters"/> (PaperSize, Orientation, ColorDepth).
    /// Возвращает <c>false</c> если настройка не удалась (paperSize = null).
    /// </summary>
    private bool ApplyGroupSettings(SheetFormatGroup group, SysPaperSize? paperSize)
    {
        bool setupOk = printSettingsManager.SetupPrintSetting(_doc, config.PrinterName, group.FormatName, group.Orientation, group.IsColorEnabled, paperSize);

        if (setupOk)
        {
            return true;
        }

        _errors.AddError("Failed to setup print setting for {Format}", group.FormatName);
        logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);

        return false;
    }

    /// <summary>
    /// Печатает все листы группы через <see cref="SheetExportService.ExportSheets"/>.
    /// Ошибки per-sheet накапливаются в <see cref="_errors"/> (с префиксом формата).
    /// </summary>
    private void PrintGroupSheets(SheetFormatGroup group)
    {
        SheetExportBatchResult groupResult = sheetExportService.ExportSheets(group.Sheets,
            sheet => TryPrintSheet(sheet),
            stopOnFirstError: !config.ContinueOnError);

        if (groupResult.Errors.HasErrors)
        {
            _errors.AddError(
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
        _ = paperSizeManager.GetOrCreatePaperSize(config.PrinterName, group.MinSideMm, group.MaxSideMm, out SysPaperSize? paperSize);

        return paperSize;
    }

    /// <summary>
    /// Печатает один лист: <c>SubmitPrint</c> + bounded retry проверки файла.
    /// При успехе добавляет пару в <see cref="_printed"/>.
    /// </summary>
    private bool TryPrintSheet(SheetModel sheet)
    {
        if (_doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            return false;
        }

        string tempFile = BuildTempFilePath(sheet.SheetNumber);
        PathHelper.DeleteExistsFile(tempFile);

        try
        {
            _printManager.PrintToFileName = tempFile;
            bool submitted = _printManager.SubmitPrint(viewSheet);

            if (submitted && FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                _printed.Add((sheet, tempFile));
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

    private string BuildTempFilePath(string sheetNumber)
    {
        string safeNumber = PathHelper.GetSafeFileName(sheetNumber);
        return Path.Combine(_tempDir, $"{_revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");
    }

    /// <summary>
    /// Финализация экспорта: сортировка → merge → cleanup → построение <see cref="ExportResult"/>.
    /// Использует per-execution context (<see cref="_printed"/>, <see cref="_errors"/>, <see cref="_revitFileName"/>).
    /// </summary>
    private ExportResult FinalizeExport(string exportDir, List<SheetModel> sheets, int groupCount)
    {
        if (_printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {_errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
        }

        List<(SheetModel Sheet, string TempFilePath)> ordered = OrderBySheetNumber(_printed);
        string finalPath = Path.Combine(exportDir, $"{_revitFileName}{FileExtension}");
        bool merged = pdfMerger.Combine(ordered, finalPath);
        PathHelper.CleanupFiles(ordered.Select(x => x.TempFilePath), logger);

        if (!merged)
        {
            return ExportResult.Failure(
                $"PDF merge failed after {_printed.Count}/{sheets.Count} sheets printed. "
                + _errors.ToStringWithSummary("Merge failed"),
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
        }

        if (_errors.HasErrors)
        {
            return ExportResult.Failure(
                $"Exported {_printed.Count}/{sheets.Count} sheets to {finalPath}. "
                + _errors.ToStringWithSummary("Partial success"),
                sheetsCount: sheets.Count, errorsCount: _errors.Count);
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
