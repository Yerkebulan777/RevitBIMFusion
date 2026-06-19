using CommonUtils.FileSystem;
using ExportModule.Core;
using System.IO;

namespace ExportModule.Services;

/// <summary>
/// Shared helper to build <see cref="ExportResult"/> from a
/// <see cref="SheetExportBatchResult"/>. Centralises the success/failure
/// branching logic so every sheet-based processor does it the same way.
/// </summary>
/// <remarks>
/// This is a pure transformation — no I/O, no logging, no side effects beyond
/// the directory-size estimation which is a read-only filesystem query.
/// </remarks>
public static class ExportResultBuilder
{
    /// <summary>
    /// Builds an <see cref="ExportResult"/> from a batch result and export
    /// directory. The caller must provide the total sheet count because not
    /// all batches process every sheet (some may be skipped by pre-checks).
    /// </summary>
    /// <param name="batch">Result of <c>SheetExportService.ExportSheets</c>.</param>
    /// <param name="exportDir">Directory where exported files were placed.</param>
    /// <param name="totalSheets">Total number of sheets in the original list (for diagnostics).</param>
    /// <param name="formatLabel">Optional label for log-like messages (e.g. "DWG", "PDF").</param>
    public static ExportResult FromBatch(
        SheetExportBatchResult batch,
        string exportDir,
        int totalSheets,
        string? formatLabel = null)
    {
        string label = formatLabel ?? "Export";
        long outputSizeBytes = PathHelper.EstimateDirectorySize(exportDir);

        if (batch.HasFailures)
        {
            string message = $"{label} completed with errors. Exported {batch.SuccessCount} of {batch.TotalCount} sheets.";
            return ExportResult.Failure(
                batch.Errors.ToStringWithSummary(message),
                sheetsCount: totalSheets,
                errorsCount: batch.Errors.Count);
        }

        return batch.SuccessCount > 0
            ? ExportResult.Success(
                exportDir,
                TimeSpan.Zero,
                sheetsCount: totalSheets,
                outputSizeBytes: outputSizeBytes)
            : ExportResult.Failure(
            $"No sheets were successfully exported to {label}",
            sheetsCount: totalSheets,
            errorsCount: batch.Errors.Count);
    }

    /// <summary>
    /// Builds a success result for a single-output-file export (e.g. NWC, merged PDF).
    /// </summary>
    public static ExportResult FromSingleFile(string outputPath, int sheetCount = 1)
    {
        long fileSize = File.Exists(outputPath) ? new FileInfo(outputPath).Length : 0;
        return ExportResult.Success(outputPath, TimeSpan.Zero,
            sheetsCount: sheetCount, outputSizeBytes: fileSize);
    }

    /// <summary>
    /// Builds a success result for a merged-PDF export where the final output
    /// is a single file (not a directory).
    /// </summary>
    public static ExportResult FromMergedPdf(string outputPath, int totalSheets, long fileSize)
    {
        return ExportResult.Success(outputPath, TimeSpan.Zero,
            sheetsCount: totalSheets, outputSizeBytes: fileSize);
    }
}
