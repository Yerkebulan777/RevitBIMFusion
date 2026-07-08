using CommonUtils.Diagnostics;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int SuccessCount, int TotalCount, int SkippedCount, ErrorCollector Errors);

/// <summary>Пакетный экспорт листов.</summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>ResultFile не допускает частичный успех.</summary>
    private const bool StopOnFirstError = true;

    /// <summary>Экспортирует листы и собирает ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        var errors = new ErrorCollector();
        int failedCount = 0;
        int successCount = 0;
        int total = sheets.Count;

        foreach (SheetModel sheet in sheets)
        {
            if (TryExportSheet(sheet, exportSheet, errors))
            {
                successCount++;
            }
            else
            {
                failedCount++;

                if (StopOnFirstError)
                {
                    break;
                }
            }
        }

        int skipped = total - successCount - failedCount;

        if (total > 0)
        {
            logger.LogInformation("Sheets: ok {Success}/{Total}, failed {Failed}, skipped {Skipped}",
                successCount, total, failedCount, skipped);
        }

        return new SheetExportBatchResult(successCount, total, skipped, errors);
    }

    private bool TryExportSheet(SheetModel sheet, Func<SheetModel, bool> exportSheet, ErrorCollector errors)
    {
        try
        {
            if (exportSheet(sheet))
            {
                return true;
            }

            errors.AddError("Sheet '{0} - {1}': export returned false.", sheet.SheetNumber, sheet.SheetName);
            logger.LogWarning("Sheet {SheetNumber}: export returned false", sheet.SheetNumber);
            return false;
        }
        catch (Exception ex)
        {
            errors.AddError("Sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
            logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
            return false;
        }
    }
}
