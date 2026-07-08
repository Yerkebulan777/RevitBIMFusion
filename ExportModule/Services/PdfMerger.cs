using CommonUtils.FileSystem;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Services;

/// <summary>Слияние PDF-файлов с добавлением закладок.</summary>
public static class PdfMerger
{
    /// <summary>
    /// Итоговые числа merge: сколько листов слито в результат и сколько страниц в
    /// финальном PDF. Позволяет вызывающему сформировать единый отчёт «Printed X/Total,
    /// Merged Y/X» и принять решение об ошибке, не вычисляя числа повторно.
    /// </summary>
    public sealed record MergeOutcome(int MergedSheets, int TotalPages)
    {
        /// <summary>True, если merge физически записал хотя бы одну страницу.</summary>
        public bool HasOutput => TotalPages > 0;
    }

    /// <summary>
    /// Объединяет временные PDF в один файл. В <paramref name="outcome"/> возвращает
    /// итоговые числа (слитые листы, страницы): позволяет вызывающему отличить
    /// «слили не всё» от «слили всё», залогировать единый отчёт и вернуть Failure при
    /// потере листов.
    /// </summary>
    public static bool Combine(IReadOnlyList<SheetModel>? items, string outputPath, ILogger logger, out MergeOutcome outcome)
    {
        if (items is null || items.Count == 0)
        {
            outcome = new MergeOutcome(0, 0);
            logger.LogWarning("PdfMerger.Combine called with empty items list");
            return false;
        }

        // iTextSharp не перезаписывает существующий файл.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        try
        {
            int totalPages = MergePages(items, outputPath, logger, out int merged);
            bool finalized = FinalizeMerge(items.Count, totalPages, outputPath, logger);

            // Полный отказ merge (0 страниц): весь набор считается пропущенным —
            // ни один лист не попал в результат.
            if (!finalized)
            {
                merged = 0;
            }

            outcome = new MergeOutcome(merged, totalPages);
            return finalized;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PDF merge failed: {Message}", ex.Message);
            FileCleaner.DeleteExistsFile(outputPath, logger);
            outcome = new MergeOutcome(0, 0);
            return false;
        }
    }

    /// <summary>Открывает PdfCopy на запись и прогоняет все страницы. Возвращает число записанных
    /// страниц, в <paramref name="merged"/> — число листов, попавших в результат.</summary>
    private static int MergePages(
        IReadOnlyList<SheetModel> items,
        string outputPath,
        ILogger logger,
        out int merged)
    {
        using FileStream stream = new(outputPath, FileMode.Create);
        using Document document = new();
        using PdfCopy copy = new(document, stream);
        document.Open();

        int totalPages = 0;
        merged = 0;

        foreach (SheetModel sheet in items)
        {
            totalPages = AppendSheetPages(copy, sheet, totalPages, logger, out bool sheetMerged);
            merged += sheetMerged ? 1 : 0;
        }

        return totalPages;
    }

    /// <summary>Добавляет все страницы листа. Закладка только на первой странице.
    /// В <paramref name="merged"/> — true, если лист дал хотя бы одну страницу.</summary>
    private static int AppendSheetPages(PdfCopy copy, SheetModel sheet, int totalPages, ILogger logger, out bool merged)
    {
        string? tempPath = sheet.TempFilePath;
        if (tempPath is null || !File.Exists(tempPath))
        {
            logger.LogWarning("Temp PDF not found, skipping: {Path}", tempPath ?? "(null)");
            merged = false;
            return totalPages;
        }

        using PdfReader reader = new(tempPath);

        int pagesAdded = 0;
        for (int pageNum = 1; pageNum <= reader.NumberOfPages; pageNum++)
        {
            totalPages = AppendSinglePage(copy, sheet, reader, pageNum, totalPages, logger, ref pagesAdded);
        }

        copy.FreeReader(reader);

        // Лист присутствовал, но ни одна страница не добавилась — все упали в AppendSinglePage.
        merged = pagesAdded > 0;

        return totalPages;
    }

    /// <summary>Добавляет одну страницу в PdfCopy и ставит закладку на первой странице листа.
    /// Увеличивает <paramref name="pagesAdded"/> при успехе, чтобы вызывающий мог отличить
    /// полностью провалившийся лист от частично добавленного.</summary>
    private static int AppendSinglePage(PdfCopy copy, SheetModel sheet, PdfReader reader, int pageNum, int totalPages, ILogger logger, ref int pagesAdded)
    {
        try
        {
            PdfImportedPage page = copy.GetImportedPage(reader, pageNum);
            int absolutePage = ++totalPages;
            copy.AddPage(page);
            pagesAdded++;

            if (pageNum == 1)
            {
                AddBookmark(copy, absolutePage, BuildBookmarkTitle(sheet));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add page {Page} from {Path}", pageNum, sheet.TempFilePath);
        }

        return totalPages;
    }

    private static void AddBookmark(PdfCopy copy, int absolutePage, string title)
    {
        _ = new PdfOutline(
            copy.RootOutline,
            PdfAction.GotoLocalPage(absolutePage, new PdfDestination(PdfDestination.FIT), copy),
            title);
    }

    private static string BuildBookmarkTitle(SheetModel sheet) =>
        string.IsNullOrEmpty(sheet.SheetNumber)
            ? sheet.SheetName
            : $"{sheet.SheetNumber} — {sheet.SheetName}";

    /// <summary>Логирует результат merge и удаляет пустой выходной файл.</summary>
    private static bool FinalizeMerge(int sheetCount, int totalPages, string outputPath, ILogger logger)
    {
        if (totalPages == 0)
        {
            logger.LogError("Merge produced 0 pages; deleting output file");
            FileCleaner.DeleteExistsFile(outputPath, logger);
            return false;
        }

        logger.LogInformation("Merged {Sheets} sheets into {Pages} pages: {Output}", sheetCount, totalPages, Path.GetFileName(outputPath));
        return true;
    }
}
