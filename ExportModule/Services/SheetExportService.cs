using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int SuccessCount, int TotalCount, ErrorCollector Errors)
{
    public bool HasFailures => Errors.HasErrors;
}

/// <summary>Итерация по листам с единообразной обработкой ошибок.</summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Интервал логирования прогресса (листов).</summary>
    private const int ProgressInterval = 50;

    /// <summary>Итерирует по листам, вызывая функцию экспорта и собирая ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyList<SheetModel> sheets, Func<SheetModel, bool> exportSheet, bool stopOnFirstError)
    {
        ErrorCollector errors = new();
        int successCount = 0;
        int failedCount = 0;
        int total = sheets.Count;
        int nextProgressThreshold = ProgressInterval;

        foreach (SheetModel sheet in sheets)
        {
            bool shouldStop = TryExportSheet(sheet, exportSheet, errors, ref successCount, ref failedCount);
            LogProgressIfNeeded(total, successCount, failedCount, ref nextProgressThreshold);

            if (shouldStop && stopOnFirstError)
            {
                break;
            }
        }

        LogFinalProgress(total, successCount, failedCount);
        return new SheetExportBatchResult(successCount, total, errors);
    }

    /// <summary>Выполняет экспорт листа с обработкой ошибок. Возвращает true, если была ошибка.</summary>
    private bool TryExportSheet(SheetModel sheet, Func<SheetModel, bool> exportSheet, ErrorCollector errors, ref int successCount, ref int failedCount)
    {
        try
        {
            if (exportSheet(sheet))
            {
                successCount++;
                logger.LogDebug(
                    "Exported sheet {SheetNumber} ({SheetName})",
                    sheet.SheetNumber, sheet.SheetName);
                return false;
            }

            failedCount++;
            errors.AddError(
                "Failed to export sheet '{SheetNumber} - {SheetName}': export function returned false.",
                sheet.SheetNumber, sheet.SheetName);
            logger.LogWarning(
                "Failed to export sheet {SheetNumber} ({SheetName}): export returned false",
                sheet.SheetNumber, sheet.SheetName);
            return true;
        }
        catch (Exception ex)
        {
            failedCount++;
            errors.AddError(
                "Failed to export sheet '{SheetNumber} - {SheetName}': {Message}",
                sheet.SheetNumber, sheet.SheetName, ex.Message);
            logger.LogWarning(ex,
                "Failed to export sheet {SheetNumber} ({SheetName})",
                sheet.SheetNumber, sheet.SheetName);
            return true;
        }
    }

    /// <summary>Логирует прогресс каждые ProgressInterval обработанных листов.</summary>
    private void LogProgressIfNeeded(int total, int successCount, int failedCount, ref int nextProgressThreshold)
    {
        int processed = successCount + failedCount;
        if (processed < nextProgressThreshold)
        {
            return;
        }

        logger.LogInformation(
            "Export progress: {Processed} of {Total} sheets processed ({Success} ok, {Failed} failed)",
            processed, total, successCount, failedCount);

        nextProgressThreshold += ProgressInterval;
    }

    private void LogFinalProgress(int total, int successCount, int failedCount)
    {
        if (total == 0)
        {
            return;
        }

        logger.LogInformation(
            "Export finished: {Processed} of {Total} sheets processed ({Success} ok, {Failed} failed)",
            successCount + failedCount, total, successCount, failedCount);
    }
}
