using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Services;

/// <summary>
/// Слияние PDF-файлов с добавлением закладок.
/// </summary>
public static class PdfMerger
{
    /// <summary>
    /// Объединяет временные PDF в один файл.
    /// </summary>
    /// <param name="items">Пары (модель листа, путь к файлу).</param>
    /// <param name="outputPath">Путь к итоговому файлу.</param>
    /// <param name="logger">Логгер для диагностических сообщений.</param>
    /// <param name="addBookmarks">Добавлять ли закладки (по умолчанию true).</param>
    /// <returns>True, если успешно.</returns>
    public static bool Combine(IReadOnlyList<(SheetModel Sheet, string TempFilePath)>? items, string outputPath, ILogger logger, bool addBookmarks = true)
    {
        if (items is null || items.Count == 0)
        {
            logger.LogWarning("PdfMerger.Combine called with empty items list");
            return false;
        }

        // iTextSharp не перезаписывает существующий файл.
        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }

        try
        {
            int totalPages = MergePages(items, outputPath, addBookmarks, logger);
            return FinalizeMerge(items.Count, totalPages, outputPath, logger);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PDF merge failed: {Message}", ex.Message);
            TryDeleteOutput(outputPath);
            return false;
        }
    }

    /// <summary>
    /// Открывает <see cref="PdfCopy"/> на запись и прогоняет все страницы.
    /// Возвращает количество записанных страниц.
    /// </summary>
    private static int MergePages(
        IReadOnlyList<(SheetModel Sheet, string TempFilePath)> items,
        string outputPath,
        bool addBookmarks,
        ILogger logger)
    {
        using FileStream stream = new(outputPath, FileMode.Create);
        using Document document = new();
        using PdfCopy copy = new(document, stream);
        document.Open();

        int totalPages = 0;

        foreach ((SheetModel sheet, string tempPath) in items)
        {
            totalPages = AppendSheetPages(copy, sheet, tempPath, addBookmarks, totalPages, logger);
        }

        return totalPages;
    }

    /// <summary>
    /// Добавляет все страницы одного листа в <see cref="PdfCopy"/>.
    /// Закладка ставится только на первую страницу (для многостраничных листов).
    /// Возвращает обновлённый счётчик totalPages.
    /// </summary>
    private static int AppendSheetPages(PdfCopy copy, SheetModel sheet, string tempPath, bool addBookmarks, int totalPages, ILogger logger)
    {
        if (!File.Exists(tempPath))
        {
            logger.LogWarning("Temp PDF not found, skipping: {Path}", tempPath);
            return totalPages;
        }

        using PdfReader reader = new(tempPath);

        for (int pageNum = 1; pageNum <= reader.NumberOfPages; pageNum++)
        {
            totalPages = AppendSinglePage(copy, sheet, reader, pageNum, addBookmarks, totalPages, logger);
        }

        return totalPages;
    }

    /// <summary>
    /// Добавляет одну страницу в <see cref="PdfCopy"/>; ставит закладку если это первая
    /// страница листа и <paramref name="addBookmarks"/> = true.
    /// </summary>
    private static int AppendSinglePage(PdfCopy copy, SheetModel sheet, PdfReader reader, int pageNum, bool addBookmarks, int totalPages, ILogger logger)
    {
        try
        {
            PdfImportedPage page = copy.GetImportedPage(reader, pageNum);
            int absolutePage = ++totalPages;
            copy.AddPage(page);

            if (addBookmarks && pageNum == 1)
            {
                AddBookmark(copy, absolutePage, BuildBookmarkTitle(sheet));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add page {Page} from {Path}", pageNum, reader.ToString());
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

    /// <summary>
    /// Логирует результат merge и удаляет пустой выходной файл (если страниц 0).
    /// </summary>
    private static bool FinalizeMerge(int sheetCount, int totalPages, string outputPath, ILogger logger)
    {
        if (totalPages == 0)
        {
            logger.LogError("Merge produced 0 pages; deleting output file");
            TryDeleteOutput(outputPath);
            return false;
        }

        logger.LogInformation(
            "Merged {Sheets} sheets → {Pages} pages → {Output}",
            sheetCount, totalPages, Path.GetFileName(outputPath));
        return true;
    }

    private static void TryDeleteOutput(string outputPath)
    {
        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }
    }
}
