using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>
/// Result of a sheet export batch operation.
/// </summary>
public sealed record SheetExportBatchResult(
    int SuccessCount,
    int TotalCount,
    ErrorCollector Errors)
{
    public bool HasFailures => Errors.HasErrors;
    public bool AllSucceeded => SuccessCount == TotalCount && !Errors.HasErrors;
}

/// <summary>
/// Service for iterating over sheets with unified error handling.
/// Replaces the duplicated <c>foreach + try/catch + StringBuilder</c> pattern
/// in per-sheet export processors.
/// </summary>
/// <remarks>
/// Orchestration concern: the caller decides what happens on success/failure
/// (e.g. log, open folder, return to UI). This service only owns the
/// iteration mechanics and error collection.
/// </remarks>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Периодичность логирования прогресса (листов).</summary>
    private const int ProgressInterval = 50;

    /// <summary>
    /// Итерирует по всем листам, вызывая <paramref name="exportSheet"/> для каждого.
    /// Собирает ошибки и уважает <paramref name="stopOnFirstError"/>.
    /// </summary>
    /// <param name="sheets">Листы для экспорта.</param>
    /// <param name="exportSheet">
    /// Per-sheet функция экспорта. Возвращает <c>true</c> при успехе, <c>false</c> при ошибке.
    /// </param>
    /// <param name="stopOnFirstError">Если <c>true</c> — остановка на первой ошибке.</param>
    public SheetExportBatchResult ExportSheets(
        IReadOnlyList<SheetModel> sheets,
        Func<SheetModel, bool> exportSheet,
        bool stopOnFirstError)
    {
        if (sheets is null)
        {
            throw new ArgumentNullException(nameof(sheets));
        }

        if (exportSheet is null)
        {
            throw new ArgumentNullException(nameof(exportSheet));
        }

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

    /// <summary>
    /// Выполняет <paramref name="exportSheet"/> под try/catch, логирует результат,
    /// добавляет ошибку в <paramref name="errors"/>. Возвращает <c>true</c> если была ошибка.
    /// </summary>
    private bool TryExportSheet(
        SheetModel sheet,
        Func<SheetModel, bool> exportSheet,
        ErrorCollector errors,
        ref int successCount,
        ref int failedCount)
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

    /// <summary>
    /// Логирует прогресс каждые <see cref="ProgressInterval"/> обработанных листов.
    /// </summary>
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
            total, total, successCount, failedCount);
    }
}
