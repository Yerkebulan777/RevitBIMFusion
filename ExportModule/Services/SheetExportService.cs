using CommonUtils.Diagnostics;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int SuccessCount, int TotalCount, int SkippedCount, ErrorCollector Errors);

/// <summary>Итерация по листам с единообразной обработкой ошибок.</summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>
    /// Инвариант «нет частичного успеха»: контракт ResultFile требует, чтобы команда выполнилась
    /// полностью без единой ошибки — при первой ошибке экспорт прерывается и возвращает failed.
    /// Значение зафиксировано как константа и не является параметром контракта TaskFile.
    /// </summary>
    private const bool StopOnFirstError = true;

    /// <summary>Итерирует по листам, вызывая функцию экспорта и собирая ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        var errors = new ErrorCollector();
        int failedCount = 0;
        int successCount = 0;
        int total = sheets.Count;

        foreach (SheetModel sheet in sheets)
        {
            bool shouldStop = TryExportSheet(sheet, exportSheet, errors, ref successCount, ref failedCount);

            if (shouldStop && StopOnFirstError)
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

        return new SheetExportBatchResult(successCount, total, skipped, errors);
    }

    private bool TryExportSheet(SheetModel sheet, Func<SheetModel, bool> exportSheet, ErrorCollector errors, ref int successCount, ref int failedCount)
    {
        try
        {
            if (exportSheet(sheet))
            {
                successCount++;
                // Успешные листы учитываются в итоговой записи группы.
                return false;
            }

            failedCount++;
            errors.AddError("Failed to export sheet '{0} - {1}': export function returned false.", sheet.SheetNumber, sheet.SheetName);
            logger.LogWarning("Failed to export sheet {SheetNumber} ({SheetName}): export returned false", sheet.SheetNumber, sheet.SheetName);
            return true;
        }
        catch (Exception ex)
        {
            failedCount++;
            errors.AddError("Failed to export sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
            logger.LogWarning(ex, "Failed to export sheet {SheetNumber} ({SheetName})", sheet.SheetNumber, sheet.SheetName);
            return true;
        }
    }
}
