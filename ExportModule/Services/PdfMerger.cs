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
    /// Объединяет временные PDF в один файл. В <paramref name="skipped"/> возвращает число
    /// листов, чьи temp-файлы отсутствовали или чьи страницы все упали при добавлении:
    /// позволяет вызывающему отличить «слили не всё» от «слили всё» и вернуть Failure.
    /// </summary>
    public static bool Combine(IReadOnlyList<SheetModel>? items, string outputPath, ILogger logger, out int skipped)
    {
        if (items is null || items.Count == 0)
        {
            skipped = 0;
            logger.LogWarning("PdfMerger.Combine called with empty items list");
            return false;
        }

        // iTextSharp не перезаписывает существующий файл.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        try
        {
            int totalPages = MergePages(items, outputPath, logger, out skipped);
            bool finalized = FinalizeMerge(items.Count, totalPages, outputPath, logger);

            // Полный отказ merge (0 страниц): весь набор считается пропущенным —
            // ни один лист не попал в результат.
            if (!finalized)
            {
                skipped = items.Count;
            }

            return finalized;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PDF merge failed: {Message}", ex.Message);
            FileCleaner.DeleteExistsFile(outputPath, logger);
            skipped = items.Count;
            return false;
        }
    }

    /// <summary>Открывает PdfCopy на запись и прогоняет все страницы. Возвращает число записанных
    /// страниц, в <paramref name="skipped"/> — число листов, не попавших в результат.</summary>
    private static int MergePages(
        IReadOnlyList<SheetModel> items,
        string outputPath,
        ILogger logger,
        out int skipped)
    {
        using FileStream stream = new(outputPath, FileMode.Create);
        using Document document = new();
        using PdfCopy copy = new(document, stream);
        document.Open();

        int totalPages = 0;
        skipped = 0;

        foreach (SheetModel sheet in items)
        {
            totalPages = AppendSheetPages(copy, sheet, totalPages, logger, out int sheetSkipped);
            skipped += sheetSkipped;
        }

        return totalPages;
    }

    /// <summary>Добавляет все страницы листа. Закладка только на первой странице.
    /// В <paramref name="skipped"/> — 1, если лист не дал ни одной страницы (нет файла или все упали).</summary>
    private static int AppendSheetPages(PdfCopy copy, SheetModel sheet, int totalPages, ILogger logger, out int skipped)
    {
        string? tempPath = sheet.TempFilePath;
        if (tempPath is null || !File.Exists(tempPath))
        {
            logger.LogWarning("Temp PDF not found, skipping: {Path}", tempPath ?? "(null)");
            skipped = 1;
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
        skipped = pagesAdded == 0 ? 1 : 0;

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
