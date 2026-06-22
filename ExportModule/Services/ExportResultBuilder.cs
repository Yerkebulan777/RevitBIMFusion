using ExportModule.Core;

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

        if (batch.HasFailures)
        {
            string message = $"{label} completed with errors. Exported {batch.SuccessCount} of {batch.TotalCount} sheets.";
            return ExportResult.Failure(batch.Errors.ToStringWithSummary(message));
        }

        return batch.SuccessCount > 0
            ? ExportResult.Success(exportDir)
            : ExportResult.Failure($"No sheets were successfully exported to {label}");
    }

    /// <summary>Строит успешный результат для однофайлового экспорта (NWC, merged PDF).</summary>
    public static ExportResult FromSingleFile(string outputPath)
    {
        return ExportResult.Success(outputPath);
    }
}
