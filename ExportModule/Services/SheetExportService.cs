using CommonUtils.Diagnostics;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int SuccessCount, int TotalCount, int SkippedCount, ErrorCollector Errors)
{
    public bool HasFailures => Errors.HasErrors;
}

/// <summary>Итерация по листам с единообразной обработкой ошибок.</summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    private ErrorCollector _errors = null!;

    /// <summary>Итерирует по листам, вызывая функцию экспорта и собирая ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IEnumerable<SheetModel> sheets, Func<SheetModel, bool> exportSheet, bool stopOnFirstError)
    {
        _errors = new();
        int failedCount = 0;
        int successCount = 0;
        int total = sheets.Count();

        foreach (SheetModel sheet in sheets)
        {
            bool shouldStop = TryExportSheet(sheet, exportSheet, ref successCount, ref failedCount);

            if (shouldStop && stopOnFirstError)
            {
                break;
            }
        }

        int skipped = total - successCount - failedCount;

        if (total > 0)
        {
            logger.LogInformation("Export finished: {Success}/{Total} sheets ok, {Failed} failed, {Skipped} skipped",
                successCount, total, failedCount, skipped);
        }

        return new SheetExportBatchResult(successCount, total, skipped, _errors);
    }

    private bool TryExportSheet(SheetModel sheet, Func<SheetModel, bool> exportSheet, ref int successCount, ref int failedCount)
    {
        try
        {
            if (exportSheet(sheet))
            {
                successCount++;
                logger.LogDebug("Exported sheet {SheetNumber} ({SheetName})", sheet.SheetNumber, sheet.SheetName);
                return false;
            }

            failedCount++;
            _errors.AddError("Failed to export sheet '{0} - {1}': export function returned false.", sheet.SheetNumber, sheet.SheetName);
            logger.LogWarning("Failed to export sheet {SheetNumber} ({SheetName}): export returned false", sheet.SheetNumber, sheet.SheetName);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failedCount++;
            _errors.AddError("Failed to export sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
            logger.LogWarning(ex, "Failed to export sheet {SheetNumber} ({SheetName})", sheet.SheetNumber, sheet.SheetName);
            return true;
        }
    }
}
