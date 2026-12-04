using CommonUtils.FileSystem;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using PdfDocument = iTextSharp.text.Document;

namespace DrawingExportModule.Services;

public static class PdfFilesMerger
{
    public static readonly string[] AssemblyNames = ["BouncyCastle.Cryptography", "itextsharp"];

    internal static bool TryCombine(
        IReadOnlyList<PdfAlbumSheet> items,
        string outputPath,
        ILogger logger,
        out int mergedSheets,
        out string? failureReason)
    {
        mergedSheets = 0;
        failureReason = null;
        string albumTitle = Path.GetFileNameWithoutExtension(outputPath);
        string temporaryPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            mergedSheets = MergePages(items, temporaryPath, albumTitle, logger);

            if (mergedSheets == items.Count)
            {
                FileCleaner.MoveOver(temporaryPath, outputPath);
                return true;
            }

            failureReason = $"слито {mergedSheets} из {items.Count} листов (часть temp-PDF недоступна или повреждена)";
            logger.LogError("PDF merge incomplete: {Merged}/{Total}", mergedSheets, items.Count);
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "PDF merge failed");
            failureReason = DescribeMergeException(ex);
            return false;
        }
        finally
        {
            FileCleaner.DeleteExistsFile(temporaryPath, logger);
        }
    }

    private static string DescribeMergeException(Exception ex)
    {
        return ex is FileNotFoundException fileNotFound
            && !string.IsNullOrWhiteSpace(fileNotFound.FileName)
            && fileNotFound.FileName.Contains("itextsharp", StringComparison.OrdinalIgnoreCase)
            ? "не загружена сборка itextsharp (проверьте деплой add-in и AssemblyResolver)"
            : ex is FileNotFoundException missing ? $"не найдена сборка или файл: {missing.FileName ?? missing.Message}"
            // Наши сборки грузятся до печати; такой сбой приходит из чужого AssemblyResolve (пример: FamilyManager → CefSharp).
            : ex is BadImageFormatException badImage ? $"другой add-in Revit сломал загрузку сборок ({badImage.FileName ?? badImage.Message})"
            : ex.Message;
    }

    private static int MergePages(
        IReadOnlyList<PdfAlbumSheet> items, string outputPath, string albumTitle, ILogger logger)
    {
        using FileStream stream = new(outputPath, FileMode.CreateNew);
        using PdfDocument document = new();
        using PdfCopy copy = new(document, stream);
        _ = document.AddTitle(albumTitle);
        document.Open();
        copy.ViewerPreferences = PdfWriter.PageModeUseOutlines;

        PdfAlbumOutline outline = new();
        int merged = 0;
        int absolutePage = 0;

        foreach (PdfAlbumSheet sheet in items)
        {
            if (TryAppendSheetPages(copy, outline, sheet, logger, ref absolutePage))
            {
                merged++;
            }
        }

        outline.Write(copy, albumTitle);
        return merged;
    }

    private static bool TryAppendSheetPages(
        PdfCopy copy, PdfAlbumOutline outline, PdfAlbumSheet sheet, ILogger logger, ref int absolutePage)
    {
        string? tempPath = sheet.SourcePath;
        if (string.IsNullOrWhiteSpace(tempPath) || !File.Exists(tempPath))
        {
            logger.LogError("PDF merge skip: temp file missing for sheet {SheetNumber} ({Path})", sheet.Number, tempPath);
            return false;
        }

        int sourcePage = 1;
        try
        {
            using PdfReader reader = new(tempPath);
            for (; sourcePage <= reader.NumberOfPages; sourcePage++)
            {
                PdfImportedPage page = copy.GetImportedPage(reader, sourcePage);
                copy.AddPage(page);
                absolutePage++;
                outline.AddPage(reader, sourcePage, absolutePage, sheet);
            }

            copy.FreeReader(reader);
            return reader.NumberOfPages > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "PDF merge failed for sheet {SheetNumber}, page {Page}: {Path}", sheet.Number, sourcePage, tempPath);
            return false;
        }
    }
}
