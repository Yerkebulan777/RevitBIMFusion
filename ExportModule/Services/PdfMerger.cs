using CommonUtils.FileSystem;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Services;

/// <summary>Слияние PDF с закладками.</summary>
public static class PdfMerger
{
    /// <summary>Итог merge.</summary>
    public sealed record MergeOutcome(int MergedSheets, int TotalPages)
    {
        /// <summary>Есть записанные страницы.</summary>
        public bool HasOutput => TotalPages > 0;
    }

    /// <summary>Объединяет временные PDF.</summary>
    public static bool Combine(IReadOnlyList<SheetModel>? items, string outputPath, ILogger logger, out MergeOutcome outcome)
    {
        if (items is null || items.Count == 0)
        {
            outcome = new MergeOutcome(0, 0);
            logger.LogWarning("PDF merge: no items");
            return false;
        }

        // iTextSharp не перезаписывает файл.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        try
        {
            int totalPages = MergePages(items, outputPath, logger, out int merged);
            bool finalized = FinalizeMerge(items.Count, totalPages, outputPath, logger);

            if (!finalized)
            {
                merged = 0;
            }

            outcome = new MergeOutcome(merged, totalPages);
            return finalized;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PDF merge failed");
            FileCleaner.DeleteExistsFile(outputPath, logger);
            outcome = new MergeOutcome(0, 0);
            return false;
        }
    }

    /// <summary>Записывает страницы PDF.</summary>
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

    /// <summary>Добавляет страницы листа.</summary>
    private static int AppendSheetPages(PdfCopy copy, SheetModel sheet, int totalPages, ILogger logger, out bool merged)
    {
        string? tempPath = sheet.TempFilePath;
        if (tempPath is null || !File.Exists(tempPath))
        {
            logger.LogWarning("PDF missing: {Path}", tempPath ?? "(null)");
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

        merged = pagesAdded > 0;

        return totalPages;
    }

    /// <summary>Добавляет страницу PDF.</summary>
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
            logger.LogError(ex, "PDF page failed: {Page}, {Path}", pageNum, sheet.TempFilePath);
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

    /// <summary>Завершает merge.</summary>
    private static bool FinalizeMerge(int sheetCount, int totalPages, string outputPath, ILogger logger)
    {
        if (totalPages == 0)
        {
            logger.LogError("PDF merge: 0 pages");
            FileCleaner.DeleteExistsFile(outputPath, logger);
            return false;
        }

        logger.LogInformation("PDF merged: {Sheets} sheets, {Pages} pages, {Output}", sheetCount, totalPages, Path.GetFileName(outputPath));
        return true;
    }
}
