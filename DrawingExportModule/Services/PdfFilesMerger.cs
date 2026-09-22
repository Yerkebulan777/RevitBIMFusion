using CommonUtils.FileSystem;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using Exception = System.Exception;

namespace DrawingExportModule.Services;

/// <summary>Слияние PDF с закладками.</summary>
public static class PdfFilesMerger
{
    // BouncyCastle раньше itextsharp: LoadFrom itextsharp сразу просит его из AssemblyResolve.
    public static readonly string[] AssemblyNames = ["BouncyCastle.Cryptography", "itextsharp"];

    /// <summary>Объединяет временные PDF. При неуспехе <paramref name="failureReason"/> — причина для пользователя.</summary>
    public static bool TryCombine(
        IReadOnlyList<SheetModel> items,
        string outputPath,
        ILogger logger,
        out int mergedSheets,
        out string? failureReason)
    {
        failureReason = null;

        try
        {
            FileCleaner.DeleteExistsFile(outputPath, logger);
            mergedSheets = MergePages(items, outputPath, logger);

            if (mergedSheets == items.Count)
            {
                return true;
            }

            failureReason = $"слито {mergedSheets} из {items.Count} листов (часть temp-PDF недоступна или повреждена)";
            logger.LogError("PDF merge incomplete: {Merged}/{Total}", mergedSheets, items.Count);
            FileCleaner.DeleteExistsFile(outputPath, logger);
            return false;
        }
        catch (Exception ex)
        {
            FileCleaner.DeleteExistsFile(outputPath, logger);
            logger.LogError(ex, "PDF merge failed");
            mergedSheets = 0;
            failureReason = DescribeMergeException(ex);
            return false;
        }
    }

    private static string DescribeMergeException(Exception ex)
    {
        return ex is FileNotFoundException fileNotFound
            && !string.IsNullOrWhiteSpace(fileNotFound.FileName)
            && fileNotFound.FileName.Contains("itextsharp", StringComparison.OrdinalIgnoreCase)
            ? "не загружена сборка itextsharp (проверьте деплой add-in и AssemblyResolver)"
            : ex is FileNotFoundException missing ? $"не найдена сборка или файл: {missing.FileName ?? missing.Message}" : ex.Message;
    }

    /// <summary>Записывает страницы PDF.</summary>
    private static int MergePages(IReadOnlyList<SheetModel> items, string outputPath, ILogger logger)
    {
        using FileStream stream = new(outputPath, FileMode.Create);
        using Document document = new();
        using PdfCopy copy = new(document, stream);
        document.Open();

        int merged = 0;
        int absolutePage = 0;

        foreach (SheetModel sheet in items)
        {
            if (TryAppendSheetPages(copy, sheet, logger, ref absolutePage))
            {
                merged++;
            }
        }

        return merged;
    }

    /// <summary>Добавляет страницы листа.</summary>
    private static bool TryAppendSheetPages(PdfCopy copy, SheetModel sheet, ILogger logger, ref int absolutePage)
    {
        string? tempPath = sheet.TempFilePath;
        if (string.IsNullOrWhiteSpace(tempPath) || !File.Exists(tempPath))
        {
            logger.LogError("PDF merge skip: temp file missing for sheet {SheetNumber} ({Path})", sheet.SheetNumber, tempPath);
            return false;
        }

        int pagesAdded = 0;

        try
        {
            using PdfReader reader = new(tempPath);

            for (int pageNum = 1; pageNum <= reader.NumberOfPages; pageNum++)
            {
                try
                {
                    PdfImportedPage page = copy.GetImportedPage(reader, pageNum);
                    copy.AddPage(page);
                    pagesAdded++;
                    absolutePage++;

                    if (pageNum == 1)
                    {
                        AddBookmark(copy, absolutePage, sheet.ExportName!);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "PDF page failed: {Page}, {Path}", pageNum, tempPath);
                }
            }

            copy.FreeReader(reader);

            return pagesAdded == reader.NumberOfPages;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PDF reader failed for sheet {SheetNumber}: {Path}", sheet.SheetNumber, tempPath);
            return false;
        }
    }

    private static void AddBookmark(PdfCopy copy, int absolutePage, string title)
    {
        var action = PdfAction.GotoLocalPage(absolutePage, new PdfDestination(PdfDestination.FIT), copy);
        _ = new PdfOutline(copy.RootOutline, action, title);
    }

}
