using CommonUtils.FileSystem;
using ExportModule.Core;
using System.IO;

namespace ExportModule.Services;

/// <summary>Помощник для построения ExportResult из результата пакетной обработки.</summary>
public static class ExportResultBuilder
{
    /// <summary>Строит ExportResult из результата пакетной обработки и директории экспорта.</summary>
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

    /// <summary>Строит успешный результат для однофайлового экспорта (NWC, merged PDF).</summary>
    public static ExportResult FromSingleFile(string outputPath, int sheetCount = 1)
    {
        long fileSize = File.Exists(outputPath) ? new FileInfo(outputPath).Length : 0;
        return ExportResult.Success(outputPath, TimeSpan.Zero,
            sheetsCount: sheetCount, outputSizeBytes: fileSize);
    }

    /// <summary>Строит успешный результат для merged-PDF (один выходной файл).</summary>
    public static ExportResult FromMergedPdf(string outputPath, int totalSheets, long fileSize)
    {
        return ExportResult.Success(outputPath, TimeSpan.Zero,
            sheetsCount: totalSheets, outputSizeBytes: fileSize);
    }
}
