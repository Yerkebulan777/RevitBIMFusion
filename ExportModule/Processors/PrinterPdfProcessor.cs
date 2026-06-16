using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Infrastructure;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Diagnostics;
using System.IO;
using Exception = System.Exception;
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
    CustomPaperSizeManager customPaperSizeManager) : SheetProcessorBase(logger, directoryService)
{
    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    /// <summary>
    /// Кнопка доступна только если принтер реально установлен в Windows
    /// (проверка через <c>PrinterSettings.InstalledPrinters</c>).
    /// </summary>
    public override bool CanExport(UIDocument uidoc) =>
        base.CanExport(uidoc)
        && CustomPaperSizeManager.IsPrinterInstalled(config.PrinterName);

    protected override string GetExportDirectory(ExportRequest request) => Path.Combine(request.BaseExportDirectory, FolderName);

    protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
    {
        Stopwatch sw = Stopwatch.StartNew();
        logger.LogInformation(
            "Starting PDF printer export for {FileName}, {SheetCount} sheets, printer: {Printer}",
            request.RevitFileName, sheets.Count, config.PrinterName);

        _ = Directory.CreateDirectory(exportDir);
        string tempDir = config.TempDirectory ?? Path.GetTempPath();

        PrintManager printManager = doc.PrintManager;

        // Выбираем принтер один раз (если он не совпадает с текущим)
        if (!string.IsNullOrEmpty(config.PrinterName)
            && !printManager.PrinterName.Equals(config.PrinterName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(config.PrinterName);
        }

        printManager.PrintToFile = true;

        // Группировка листов по формату (или fallback на один формат)
        IReadOnlyList<SheetFormatGroup> groups = ResolveGroups(sheets);

        ErrorCollector errors = new();
        List<(SheetModel Sheet, string TempFilePath)> printed = [];
        object printedLock = new();

        foreach (SheetFormatGroup group in groups)
        {
            logger.LogInformation(
                "Processing format group: {Format} ({Min}x{Max}mm, orientation={Orientation}, {SheetCount} sheets)",
                group.FormatName, group.MinSideMm, group.MaxSideMm, group.Orientation, group.Sheets.Count);

            SysPaperSize? paperSize = ResolvePaperSize(group);

            // Per-group setup InSession PrintSetting (транзакция не нужна — InSession transient)
            bool setupOk = printSettingsManager.SetupPrintSetting(
                doc, config.PrinterName, group.FormatName,
                group.Orientation, group.IsColorEnabled, paperSize);

            if (!setupOk)
            {
                errors.AddError("Failed to setup print setting for {Format}", group.FormatName);
                logger.LogWarning("Skipping format group {Format} - setup failed", group.FormatName);
                continue;
            }

            // Печатаем все листы группы через SheetExportService (try/catch + ErrorCollector)
            SheetExportBatchResult groupResult = sheetExportService.ExportSheets(
                group.Sheets,
                sheet => TryPrintSheet(doc, sheet, request.RevitFileName, tempDir, printManager, printed, printedLock),
                stopOnFirstError: !config.ContinueOnError);

            // Агрегируем ошибки группы в общий коллектор
            if (groupResult.Errors.HasErrors)
            {
                errors.AddError(
                    "Format {Format}: {ErrorCount} error(s): {Details}",
                    group.FormatName, groupResult.Errors.Count, groupResult.Errors.ToString().TrimEnd());
            }
        }

        // Восстанавливаем дефолтные настройки печати
        printSettingsManager.RestoreDefaultSettings(doc, config.PrinterName);

        int errorsCount = errors.Count;

        if (printed.Count == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. {errors.ToStringWithSummary("All groups failed")}",
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        // Сортируем по SheetNumber и сливаем
        List<(SheetModel Sheet, string TempFilePath)> ordered = printed
            .OrderBy(x => x.Sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string finalPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");
        bool merged = pdfMerger.Combine(ordered, finalPath, addBookmarks: config.AddBookmarks);

        // Cleanup временных файлов
        PathHelper.CleanupFiles(ordered.Select(x => x.TempFilePath), logger);

        sw.Stop();

        long outputSizeBytes = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;

        if (!merged)
        {
            return ExportResult.Failure(
                $"PDF merge failed after {printed.Count}/{sheets.Count} sheets printed. "
                + errors.ToStringWithSummary("Merge failed"),
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        if (errors.HasErrors)
        {
            return ExportResult.Failure(
                $"Exported {printed.Count}/{sheets.Count} sheets to {finalPath}. "
                + errors.ToStringWithSummary("Partial success"),
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        logger.LogInformation(
            "PDF export completed in {Elapsed}ms across {GroupCount} format groups: {Output}",
            sw.ElapsedMilliseconds, groups.Count, PathHelper.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath, sw.Elapsed,
            sheetsCount: sheets.Count, outputSizeBytes: outputSizeBytes);
    }

    /// <summary>
    /// Группирует листы по формату (если <c>AutoDetectSheetFormat=true</c>), либо
    /// возвращает одну группу с дефолтным <see cref="PrinterPdfConfig.PaperFormat"/>.
    /// </summary>
    private IReadOnlyList<SheetFormatGroup> ResolveGroups(List<SheetModel> sheets)
    {
        if (config.AutoDetectSheetFormat)
        {
            return formatGrouper.Group(sheets, config.SheetSizeToleranceMm);
        }

        // Fallback: один формат для всех (старое поведение, для обратной совместимости)
        return
        [
            new SheetFormatGroup
            {
                FormatName = config.PaperFormat.ToString(),
                MinSideMm = 0,
                MaxSideMm = 0,
                Orientation = config.Orientation,
                IsColorEnabled = config.UseColor,
                Sheets = sheets,
            },
        ];
    }

    /// <summary>
    /// Ищет PaperSize в WinSpool: для ISO-форматов — поиск среди стандартных;
    /// для Custom — попытка создать новый формат через <c>AddForm</c>.
    /// </summary>
    private SysPaperSize? ResolvePaperSize(SheetFormatGroup group)
    {
        if (!config.AutoDetectSheetFormat)
        {
            // Fallback: принудительно ищем PaperFormat из конфига
            return CustomPaperSizeManager.FindMatchingPaperSize(
                IsoFormatMinSide(group.FormatName), IsoFormatMaxSide(group.FormatName),
                config.SheetSizeToleranceMm);
        }

        bool isIsoFormat = group.FormatName.Length <= 3 && group.FormatName.StartsWith("A", StringComparison.Ordinal);

        if (isIsoFormat)
        {
            // ISO формат — ищем в существующих PaperSize
            return CustomPaperSizeManager.FindMatchingPaperSize(
                group.MinSideMm, group.MaxSideMm, config.SheetSizeToleranceMm);
        }

        // Custom формат — пытаемся создать
        bool created = customPaperSizeManager.GetOrCreatePaperSize(
            config.PrinterName,
            group.MinSideMm,
            group.MaxSideMm,
            out SysPaperSize? paperSize,
            config.SheetSizeToleranceMm);

        if (created)
        {
            return paperSize;
        }

        logger.LogWarning(
            "Custom paper size {Min}x{Max}mm could not be created; falling back to {Fallback}",
            group.MinSideMm, group.MaxSideMm, config.PaperFormat);

        // Последний fallback — стандартный PaperFormat из конфига
        return CustomPaperSizeManager.FindMatchingPaperSize(
            IsoFormatMinSide(config.PaperFormat.ToString()),
            IsoFormatMaxSide(config.PaperFormat.ToString()),
            config.SheetSizeToleranceMm);
    }

    private static double IsoFormatMinSide(string formatName) => formatName switch
    {
        "A0" => 841,
        "A1" => 594,
        "A2" => 420,
        "A3" => 297,
        "A4" => 210,
        _ => 0,
    };

    private static double IsoFormatMaxSide(string formatName) => formatName switch
    {
        "A0" => 1189,
        "A1" => 841,
        "A2" => 594,
        "A3" => 420,
        "A4" => 297,
        _ => 0,
    };

    private bool TryPrintSheet(
        Document doc,
        SheetModel sheet,
        string revitFileName,
        string tempDir,
        PrintManager printManager,
        List<(SheetModel Sheet, string TempFilePath)> printed,
        object printedLock)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            return false;
        }

        string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);
        string tempFile = Path.Combine(tempDir, $"{revitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");

        PathHelper.DeleteExistsFile(tempFile);

        try
        {
            printManager.PrintToFileName = tempFile;
            bool submitted = printManager.SubmitPrint(viewSheet);

            if (submitted && FileValidator.VerifyFileWithRetry(tempFile, logger))
            {
                lock (printedLock)
                {
                    printed.Add((sheet, tempFile));
                }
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
}
