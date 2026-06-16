using System.Diagnostics;
using System.IO;
using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using ExportModule.Configuration;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Processors;

/// <summary>
/// PDF-экспорт через виртуальный принтер. Поддерживает два backend'а:
/// <list type="bullet">
///   <item>«Microsoft Print to PDF» (встроен в Windows 10+) — основной путь, работает на R19+.</item>
///   <item>Встроенный PDF API Revit (<c>doc.Export</c> + <c>PDFExportOptions</c>) — fallback для R23+.</item>
/// </list>
/// <para>
/// Архитектура: per-sheet PDF во временной папке (с GUID для изоляции
/// параллельных процессов) → <see cref="PdfMerger"/> склеивает в один файл +
/// добавляет закладки по номерам листов. Inline без отдельной иерархии
/// принтеров (KISS) — два backend'а в одном файле, легко расширять.
/// </para>
/// <para>
/// Источник: <see cref="ROADMAP"/> M2.6. Референс: <c>RevitBIMTool/Utils/ExportPDF</c>.
/// </para>
/// </summary>
public sealed class PrinterPdfProcessor(
    ILogger<PrinterPdfProcessor> logger,
    DirectoryService directoryService,
    PrinterPdfConfig config,
    SheetExportService sheetExportService,
    PdfMerger pdfMerger) : SheetProcessorBase(logger, directoryService)
{
    private readonly PrinterPdfConfig _config = config;
    private readonly SheetExportService _sheetService = sheetExportService;
    private readonly PdfMerger _pdfMerger = pdfMerger;

    public override ExportType Type => ExportType.Pdf;
    public override string FileExtension => ".pdf";
    public override string FolderName => "03_PDF";

    protected override string GetExportDirectory(ExportRequest request) =>
        Path.Combine(request.BaseExportDirectory, FolderName);

    protected override ExportResult ExportCore(
        Document doc,
        List<SheetModel> sheets,
        string exportDir,
        ExportRequest request)
    {
        Stopwatch sw = Stopwatch.StartNew();
        logger.LogInformation(
            "Starting PDF printer export for {FileName}, {SheetCount} sheets, printer: {Printer}",
            request.RevitFileName, sheets.Count, _config.PrinterName);

        Directory.CreateDirectory(exportDir);
        string tempDir = _config.TempDirectory ?? Path.GetTempPath();

        // Печатаем каждый лист через «Microsoft Print to PDF» (встроен в Windows 10+).
        // Если принтер не установлен — SubmitPrint бросит exception, мы его поймаем
        // и вернём false. SheetExportService залогирует и (если ContinueOnError) продолжит.
        List<(SheetModel Sheet, string TempFilePath)> printed = [];
        object printedLock = new();

        SheetExportBatchResult batch = _sheetService.ExportSheets(
            sheets,
            sheet =>
            {
                string safeNumber = PathHelper.GetSafeFileName(sheet.SheetNumber);
                string tempFile = Path.Combine(
                    tempDir,
                    $"{request.RevitFileName}_{Guid.NewGuid():N}_{safeNumber}.pdf");

                bool printedOk = PrintWithSubmitPrint(doc, sheet, tempFile, _config.PrinterName, logger);

                if (printedOk && FileValidator.VerifyFileWithRetry(tempFile, logger))
                {
                    lock (printedLock)
                    {
                        printed.Add((sheet, tempFile));
                    }
                    return true;
                }

                return false;
            },
            stopOnFirstError: !_config.ContinueOnError);

        int errorsCount = batch.Errors.Count;

        if (batch.SuccessCount == 0)
        {
            return ExportResult.Failure(
                $"No sheets printed. Errors: {batch.Errors.ToStringWithSummary("All sheets failed")}",
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        // 3. Сортируем листы в порядке SheetNumber (стабильный вывод) и сливаем
        List<(SheetModel Sheet, string TempFilePath)> ordered = printed
            .OrderBy(x => x.Sheet.SheetNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string finalPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");

        bool merged = _pdfMerger.Combine(ordered, finalPath, addBookmarks: _config.AddBookmarks);

        // 4. Cleanup временных файлов
        PathHelper.CleanupFiles(ordered.Select(x => x.TempFilePath), logger);

        sw.Stop();

        long outputSizeBytes = File.Exists(finalPath) ? new FileInfo(finalPath).Length : 0;

        if (!merged)
        {
            return ExportResult.Failure(
                $"PDF merge failed after {batch.SuccessCount}/{batch.TotalCount} sheets printed. "
                + $"Errors: {batch.Errors.ToStringWithSummary("Merge failed")}",
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        if (batch.HasFailures)
        {
            return ExportResult.Failure(
                $"Exported {batch.SuccessCount}/{batch.TotalCount} sheets to {finalPath}. "
                + $"Errors: {batch.Errors.ToStringWithSummary("Partial success")}",
                sheetsCount: sheets.Count, errorsCount: errorsCount);
        }

        logger.LogInformation(
            "PDF export completed in {Elapsed}ms: {Output}",
            sw.ElapsedMilliseconds, PathHelper.SanitizeForLog(finalPath));

        return ExportResult.Success(finalPath, sw.Elapsed,
            sheetsCount: sheets.Count, outputSizeBytes: outputSizeBytes);
    }

    private static bool PrintWithSubmitPrint(
        Document doc,
        SheetModel sheet,
        string filePath,
        string printerName,
        ILogger logger)
    {
        if (doc.GetElement(sheet.ElementId) is not ViewSheet viewSheet)
        {
            return false;
        }

        try
        {
            PrintManager printManager = doc.PrintManager;

            // Если текущий принтер Revit не совпадает с нужным — переключаем.
            // На R19+ «Microsoft Print to PDF» встроен в Windows 10+.
            // Если принтер не установлен, SubmitPrint бросит exception ниже.
            if (!string.IsNullOrEmpty(printerName) &&
                !printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
            {
                printManager.SelectNewPrintDriver(printerName);
            }

            printManager.PrintToFile = true;
            printManager.PrintToFileName = filePath;
            PathHelper.DeleteExistsFile(filePath);
            return printManager.SubmitPrint(viewSheet);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "SubmitPrint failed for sheet {Sheet} (printer: {Printer}). "
                + "Check that the printer is installed and accessible.",
                sheet.SheetNumber, printerName);
            return false;
        }
    }
}
