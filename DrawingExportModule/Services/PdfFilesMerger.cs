using CommonUtils.FileSystem;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging;
using PdfDocument = iTextSharp.text.Document;
using PdfPageRect = iTextSharp.text.Rectangle;

namespace DrawingExportModule.Services;

internal sealed record PdfMergeResult(bool Success, int MergedSheets, string? FailureReason);

public static class PdfFilesMerger
{
    public static readonly string[] AssemblyNames = ["BouncyCastle.Cryptography", "itextsharp"];

    private const int OutputBufferBytes = 64 * 1024;

    private sealed class MergeTarget(PdfCopy copy, PdfAlbumOutline outline, ILogger logger)
    {
        public PdfCopy Copy { get; } = copy;
        public PdfAlbumOutline Outline { get; } = outline;
        public ILogger Logger { get; } = logger;
        public int AbsolutePage { get; set; }
    }

    internal static PdfMergeResult Combine(IReadOnlyList<PdfAlbumSheet> items, string outputPath, ILogger logger)
    {
        string albumTitle = Path.GetFileNameWithoutExtension(outputPath);
        string temporaryPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            int mergedSheets = MergePages(items, temporaryPath, albumTitle, logger);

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

    private static int MergePages(IReadOnlyList<PdfAlbumSheet> items, string outputPath, string albumTitle, ILogger logger)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        using FileStream stream = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, OutputBufferBytes);
        PdfDocument document = new();
        PdfCopy copy = new(document, stream);
        int merged = 0;
        int absolutePage = 0;

        try
        {
            _ = document.AddTitle(albumTitle);
            document.Open();
            copy.ViewerPreferences = PdfWriter.PageModeUseOutlines;

            PdfAlbumOutline outline = new();
            MergeTarget target = new(copy, outline, logger);

            foreach (PdfAlbumSheet sheet in items)
            {
                if (TryAppendSheetPages(target, sheet))
                {
                    merged++;
                }
            }

            absolutePage = target.AbsolutePage;
            if (absolutePage > 0)
            {
                outline.Write(copy, albumTitle);
            }

            return merged;
        }
        finally
        {
            CloseWriter(document, copy, absolutePage > 0, logger);
        }
    }

    private static void CloseWriter(PdfDocument document, PdfCopy copy, bool hasPages, ILogger logger)
    {
        try
        {
            document.Dispose();
        }
        catch (Exception ex) when (!hasPages && ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogDebug(ex, "Ignoring PdfDocument close failure on empty album");
        }
        finally
        {
            try
            {
                copy.Dispose();
            }
            catch (Exception ex) when (!hasPages && ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogDebug(ex, "Ignoring PdfCopy close failure on empty album");
            }
        }
    }

    private static bool TryAppendSheetPages(MergeTarget target, PdfAlbumSheet sheet)
    {
        string? tempPath = sheet.SourcePath;
        if (string.IsNullOrWhiteSpace(tempPath) || !File.Exists(tempPath))
        {
            target.Logger.LogError("PDF merge skip: temp file missing for sheet {SheetNumber} ({Path})", sheet.Number, tempPath);
            return false;
        }

        string? overlayPath = sheet.OverlayPath;
        if (overlayPath is not null && (string.IsNullOrWhiteSpace(overlayPath) || !File.Exists(overlayPath)))
        {
            target.Logger.LogError("PDF merge skip: overlay file missing for sheet {SheetNumber} ({Path})", sheet.Number, overlayPath);
            return false;
        }

        int sourcePage = 1;

        try
        {
            using PdfReader reader = new(tempPath);
            using PdfReader? overlayReader = overlayPath is null ? null : new PdfReader(overlayPath);

            if (overlayReader is not null && overlayReader.NumberOfPages != reader.NumberOfPages)
            {
                target.Logger.LogError(
                    "PDF merge skip: page count mismatch for sheet {SheetNumber} (base={BasePages}, overlay={OverlayPages})",
                    sheet.Number,
                    reader.NumberOfPages,
                    overlayReader.NumberOfPages);
                return false;
            }

            try
            {
                for (; sourcePage <= reader.NumberOfPages; sourcePage++)
                {
                    int nextAbsolutePage = target.AbsolutePage + 1;
                    target.Outline.AddPage(reader, sourcePage, nextAbsolutePage, sheet);

                    PdfImportedPage page = target.Copy.GetImportedPage(reader, sourcePage);

                    if (overlayReader is not null)
                    {
                        int baseRotation = PdfPageOverlay.NormalizeRotation(reader.GetPageRotation(sourcePage));
                        int overlayRotation = PdfPageOverlay.NormalizeRotation(overlayReader.GetPageRotation(sourcePage));
                        PdfPageRect baseSize = reader.GetPageSize(sourcePage);
                        PdfPageRect overlaySize = overlayReader.GetPageSize(sourcePage);
                        if (baseRotation != overlayRotation
                            || Math.Abs(baseSize.Left - overlaySize.Left) > 1.0f
                            || Math.Abs(baseSize.Bottom - overlaySize.Bottom) > 1.0f
                            || Math.Abs(baseSize.Width - overlaySize.Width) > 1.0f
                            || Math.Abs(baseSize.Height - overlaySize.Height) > 1.0f)
                        {
                            target.Logger.LogError(
                                "PDF merge skip: overlay geometry mismatch for sheet {SheetNumber}, page {Page} (base={BaseX},{BaseY} {BaseW}x{BaseH}@{BaseRot}, overlay={OverlayX},{OverlayY} {OverlayW}x{OverlayH}@{OverlayRot})",
                                sheet.Number,
                                sourcePage,
                                baseSize.Left,
                                baseSize.Bottom,
                                baseSize.Width,
                                baseSize.Height,
                                baseRotation,
                                overlaySize.Left,
                                overlaySize.Bottom,
                                overlaySize.Width,
                                overlaySize.Height,
                                overlayRotation);
                            return false;
                        }

                        PdfPageOverlay.StripFullPageWhiteBackground(overlayReader, sourcePage);
                        PdfImportedPage overlayPage = target.Copy.GetImportedPage(overlayReader, sourcePage);
                        var placement = new OverlayPagePlacement(
                            reader,
                            sourcePage,
                            page,
                            overlayPage,
                            sheet.OverlayOffsetXPt,
                            sheet.OverlayOffsetYPt);
                        PdfPageOverlay.StampOverlay(target.Copy, placement);
                    }

                    target.Copy.AddPage(page);
                    target.AbsolutePage = nextAbsolutePage;
                }

                return reader.NumberOfPages > 0;
            }
            finally
            {
                try
                {
                    if (overlayReader is not null)
                    {
                        target.Copy.FreeReader(overlayReader);
                    }
                }
                finally
                {
                    target.Copy.FreeReader(reader);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            target.Logger.LogError(ex, "PDF merge failed for sheet {SheetNumber}, page {Page}: {Path}", sheet.Number, sourcePage, tempPath);
            return false;
        }
    }
}
