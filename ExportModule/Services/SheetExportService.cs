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
/// Replaces the duplicated foreach+try/catch+StringBuilder pattern
/// in DwgExportProcessor and (future) PrinterPdfProcessor.
/// </summary>
/// <remarks>
/// Orchestration concern: the caller decides what happens on success/failure
/// (e.g. log, open folder, return to UI). This service only owns the
/// iteration mechanics and error collection.
/// </remarks>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>
    /// Iterates over all sheets and calls <paramref name="exportSheet"/> for each.
    /// Collects errors and respects <paramref name="stopOnFirstError"/>.
    /// </summary>
    /// <param name="sheets">Sheets to export.</param>
    /// <param name="exportSheet">
    /// Per-sheet export function. Returns true on success, false on failure.
    /// The sheet's SheetNumber and SheetName are available for logging.
    /// </param>
    /// <param name="stopOnFirstError">If true, stops at the first failure.</param>
    /// <returns>Batch result with success count and collected errors.</returns>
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
        int total = sheets.Count;
        const int progressInterval = 50; // Логируем прогресс каждые 50 листов
        int nextProgressThreshold = progressInterval;

        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (exportSheet(sheet))
                {
                    successCount++;
                    logger.LogDebug(
                        "Exported sheet {SheetNumber} ({SheetName})",
                        sheet.SheetNumber, sheet.SheetName);
                }
                else
                {
                    errors.AddError(
                        "Failed to export sheet '{SheetNumber} - {SheetName}': export function returned false.",
                        sheet.SheetNumber, sheet.SheetName);
                    logger.LogWarning(
                        "Failed to export sheet {SheetNumber} ({SheetName}): export returned false",
                        sheet.SheetNumber, sheet.SheetName);

                    if (stopOnFirstError)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                errors.AddError(
                    "Failed to export sheet '{SheetNumber} - {SheetName}': {Message}",
                    sheet.SheetNumber, sheet.SheetName, ex.Message);
                logger.LogWarning(ex,
                    "Failed to export sheet {SheetNumber} ({SheetName})",
                    sheet.SheetNumber, sheet.SheetName);

                if (stopOnFirstError)
                {
                    break;
                }
            }

            // M4: периодический прогресс в Information (виден в Release).
            // Используем 1-based счётчик (sheetIndex + 1), а не `processed`, чтобы
            // не считать ошибки как «обработанные листы» — это давало слишком
            // частые логи на error-сценариях (off-by-one в прежней версии).
            int sheetIndex = successCount + errors.Count;
            if (sheetIndex >= nextProgressThreshold)
            {
                logger.LogInformation(
                    "Export progress: {Processed} of {Total} sheets processed ({Success} ok, {Failed} failed)",
                    sheetIndex, total, successCount, errors.Count);
                nextProgressThreshold += progressInterval;
            }
        }

        // Финальный прогресс если листов > 0
        if (total > 0)
        {
            logger.LogInformation(
                "Export finished: {Processed} of {Total} sheets processed ({Success} ok, {Failed} failed)",
                total, total, successCount, errors.Count);
        }

        return new SheetExportBatchResult(successCount, total, errors);
    }
}
