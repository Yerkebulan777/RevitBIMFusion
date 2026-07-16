using CommonUtils.FileSystem;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using Exception = System.Exception;
using Path = System.IO.Path;

namespace ExportModule.Services;

/// <summary>Слияние PDF с закладками.</summary>
public static class PdfFilesMerger
{
    /// <summary>Объединяет временные PDF.</summary>
    public static bool TryCombine(IReadOnlyList<SheetModel> items, string outputPath, ILogger logger, out int mergedSheets)
    {
        try
        {
            FileCleaner.DeleteExistsFile(outputPath, logger);
            mergedSheets = MergePages(items, outputPath, logger);
            return mergedSheets == items.Count;
        }
        catch (Exception ex)
        {
            FileCleaner.DeleteExistsFile(outputPath, logger);
            logger.LogError(ex, "PDF merge failed");
            mergedSheets = 0;
            return false;
        }
    }

    /// <summary>Записывает страницы PDF.</summary>
    private static int MergePages(IReadOnlyList<SheetModel> items, string outputPath, ILogger logger)
    {
        using FileStream stream = new(outputPath, FileMode.Create);
        using Document document = new();
        using PdfCopy copy = new(document, stream);
        document.Open();

        int merged = 0;

        foreach (SheetModel sheet in items)
        {
            if (TryAppendSheetPages(copy, sheet, logger))
            {
                merged++;
            }
        }

        return merged;
    }

    /// <summary>Добавляет страницы листа.</summary>
    private static bool TryAppendSheetPages(PdfCopy copy, SheetModel sheet, ILogger logger)
    {
        int pagesAdded = 0;

        string? tempPath = sheet.TempFilePath;
        using PdfReader reader = new(tempPath);

        if (!string.IsNullOrWhiteSpace(tempPath) && File.Exists(tempPath))
        {
            for (int pageNum = 1; pageNum <= reader.NumberOfPages; pageNum++)
            {
                try
                {
                    PdfImportedPage page = copy.GetImportedPage(reader, pageNum);
                    copy.AddPage(page);
                    pagesAdded++;

                    if (pageNum == 1)
                    {
                        AddBookmark(copy, pagesAdded, $"{sheet.SheetNumber} — {sheet.SheetName}");
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "PDF page failed: {Page}, {Path}", pageNum, tempPath);
                }
            }

            copy.FreeReader(reader);
        }

        return pagesAdded == reader.NumberOfPages;
    }

    private static void AddBookmark(PdfCopy copy, int absolutePage, string title)
    {
        var action = PdfAction.GotoLocalPage(absolutePage, new PdfDestination(PdfDestination.FIT), copy);
        _ = new PdfOutline(copy.RootOutline, action, title);
    }

}
