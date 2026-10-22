using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace DrawingExportModule.Services;

public sealed record SheetExportBatchResult(int TotalCount, int SuccessCount, string? Error);

public sealed record BatchFailureSpec(string ActionLabel, string Verb, string DeferredAction);

public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        int successCount = 0;
        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (!exportSheet(sheet))
                {
                    logger.LogWarning("Sheet {SheetNumber}: export failed", sheet.SheetNumber);
                    return new SheetExportBatchResult(sheets.Count, successCount, $"Sheet '{sheet.SheetNumber}': export failed");
                }

                successCount++;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Ошибка экспорта листа '{SheetNumber}'", sheet.SheetNumber);
                return new SheetExportBatchResult(sheets.Count, successCount, $"Sheet '{sheet.SheetNumber}': {ex.Message}");
            }
        }

        return new SheetExportBatchResult(sheets.Count, successCount, null);
    }


    public static string BuildIncompleteBatchMessage(BatchFailureSpec spec, int successCount, int totalCount, string? details = null, string? error = null)
    {
        string summary = $"{spec.ActionLabel} — {spec.Verb} {successCount} из {totalCount} валидных листов ({spec.DeferredAction}).";

        if (details is not null)
        {
            summary += details;
        }

        return error is { Length: > 0 } ? summary + Environment.NewLine + error : summary;
    }

}
