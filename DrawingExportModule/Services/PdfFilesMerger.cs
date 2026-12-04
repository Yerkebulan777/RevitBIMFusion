using CommonUtils.FileSystem;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using PdfDocument = iTextSharp.text.Document;

namespace DrawingExportModule.Services;

public static class PdfFilesMerger
{
    public static readonly string[] AssemblyNames = ["BouncyCastle.Cryptography", "itextsharp"];

    private sealed class MergeTarget(PdfCopy copy, PdfAlbumOutline outline, ILogger logger, PdfMergeOptions? options)
    {
        public PdfCopy Copy { get; } = copy;
        public PdfAlbumOutline Outline { get; } = outline;
        public ILogger Logger { get; } = logger;
        public PdfMergeOptions? Options { get; } = options;
        public int AbsolutePage { get; set; }
    }

    internal static PdfMergeResult Combine(IReadOnlyList<PdfAlbumSheet> items, string outputPath, ILogger logger, PdfMergeOptions? options = null)
    {
        string albumTitle = Path.GetFileNameWithoutExtension(outputPath);
        string temporaryPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            int mergedSheets = MergePages(items, temporaryPath, albumTitle, logger, options);

            if (mergedSheets == items.Count)
            {
                FileCleaner.MoveOver(temporaryPath, outputPath);
                return new PdfMergeResult(Success: true, mergedSheets, FailureReason: null);
            }

            string reason = $"слито {mergedSheets} из {items.Count} листов (часть temp-PDF недоступна или повреждена)";
            logger.LogError("PDF merge incomplete: {Merged}/{Total}", mergedSheets, items.Count);
            return new PdfMergeResult(Success: false, mergedSheets, reason);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "PDF merge failed");
            return new PdfMergeResult(Success: false, MergedSheets: 0, DescribeMergeException(ex));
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

    private static int MergePages(IReadOnlyList<PdfAlbumSheet> items, string outputPath, string albumTitle, ILogger logger, PdfMergeOptions? options)
    {
        using FileStream stream = new(outputPath, FileMode.CreateNew);
        using PdfDocument document = new();
        using PdfCopy copy = new(document, stream);
        _ = document.AddTitle(albumTitle);
        document.Open();
        copy.ViewerPreferences = PdfWriter.PageModeUseOutlines;

        PdfAlbumOutline outline = new();
        MergeTarget target = new(copy, outline, logger, options);
        int merged = 0;

        foreach (PdfAlbumSheet sheet in items)
        {
            if (TryAppendSheetPages(target, sheet))
            {
                merged++;
            }
        }

        outline.Write(copy, albumTitle);
        return merged;
    }

    private static bool TryAppendSheetPages(MergeTarget target, PdfAlbumSheet sheet)
    {
        string? tempPath = sheet.SourcePath;
        if (string.IsNullOrWhiteSpace(tempPath) || !File.Exists(tempPath))
        {
            target.Logger.LogError("PDF merge skip: temp file missing for sheet {SheetNumber} ({Path})", sheet.Number, tempPath);
            return false;
        }

        int sourcePage = 1;
        bool grayscaleWithColorTitleBlock = target.Options?.ColorMode == PdfColorMode.GrayscaleWithColorTitleBlock;

        try
        {
            using PdfReader reader = new(tempPath);
            for (; sourcePage <= reader.NumberOfPages; sourcePage++)
            {
                if (grayscaleWithColorTitleBlock)
                {
                    PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, sourcePage, target.Options?.JpegDecoder);
                }

                PdfImportedPage page = target.Copy.GetImportedPage(reader, sourcePage);
                target.Copy.AddPage(page);
                target.AbsolutePage++;
                target.Outline.AddPage(reader, sourcePage, target.AbsolutePage, sheet);
            }

            target.Copy.FreeReader(reader);
            return reader.NumberOfPages > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            target.Logger.LogError(ex, "PDF merge failed for sheet {SheetNumber}, page {Page}: {Path}", sheet.Number, sourcePage, tempPath);
            return false;
        }
    }
}
