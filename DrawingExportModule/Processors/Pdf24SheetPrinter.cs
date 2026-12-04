using CommonUtils.FileSystem;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DrawingExportModule.Processors;

internal sealed class Pdf24SheetPrinter(ILogger logger, int outputTimeoutMs = 300_000)
{
    private const double PointsPerFoot = 72.0 * 12.0;

    public PdfAlbumSheet? Print(
        string sheetNumber,
        string basePath,
        Func<string, SheetPrintOutcome> submitBase,
        Func<string, SheetPrintOutcome, PdfAlbumSheet> collect,
        (Action Select, Func<string, SheetPrintOutcome> Submit)? titleBlock)
    {
        // Bookmarks and the overlay offset assume the base pass includes the title block.
        if (PrintAndWait(sheetNumber, basePath, submitBase) is not { } sheet)
        {
            return null;
        }

        PdfAlbumSheet albumSheet = collect(sheet.Path, sheet.Outcome);
        if (titleBlock is not { } pass)
        {
            return albumSheet;
        }

        pass.Select();
        string overlayPath = Path.ChangeExtension(basePath, null) + "-tb.pdf";
        if (PrintAndWait(sheetNumber, overlayPath, pass.Submit) is not { } overlay)
        {
            return null;
        }

        double offsetXPt = 0;
        double offsetYPt = 0;
        if (overlay.Outcome.Origin is { } overlayOrigin && sheet.Outcome.Origin is { } baseOrigin)
        {
            offsetXPt = (overlayOrigin.U - baseOrigin.U) * PointsPerFoot;
            offsetYPt = (overlayOrigin.V - baseOrigin.V) * PointsPerFoot;
            if (Math.Abs(offsetXPt) > 0.01 || Math.Abs(offsetYPt) > 0.01)
            {
                logger.LogDebug("Sheet {SheetNumber}: overlay origin offset dx={Dx:0.##}pt, dy={Dy:0.##}pt", sheetNumber, offsetXPt, offsetYPt);
            }
        }

        return albumSheet with { OverlayPath = overlay.Path, OverlayOffsetXPt = offsetXPt, OverlayOffsetYPt = offsetYPt };
    }

    private (string Path, SheetPrintOutcome Outcome)? PrintAndWait(string sheetNumber, string path, Func<string, SheetPrintOutcome> submit)
    {
        SheetPrintOutcome first = submit(path);
        if (!first.Success)
        {
            return null;
        }

        if (FileValidator.WaitForReadyFile(path, logger, outputTimeoutMs) is not null)
        {
            return (path, first);
        }

        string retryPath = Path.ChangeExtension(path, "retry.pdf");
        logger.LogWarning("Sheet {SheetNumber}: PDF24 output timed out for {File}. Retrying as {RetryFile}", sheetNumber, path, retryPath);
        SheetPrintOutcome retry = submit(retryPath);
        string? readyPath = FileValidator.WaitForReadyFile(path, logger, outputTimeoutMs, retry.Success ? retryPath : null);
        if (readyPath == retryPath)
        {
            return (retryPath, retry);
        }

        if (readyPath == path)
        {
            return (path, first);
        }

        throw new IOException($"PDF24: файл {Path.GetFileName(path)} не был готов вовремя, повторная печать листа {sheetNumber} не удалась.");
    }
}
