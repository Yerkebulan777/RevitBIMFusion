using CommonUtils.Diagnostics;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int SuccessCount, int TotalCount, ErrorCollector Errors);

/// <summary>
/// Пакетный экспорт листов.
/// </summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Экспортирует листы и собирает ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        var errors = new ErrorCollector();
        int successCount = 0;
        int total = sheets.Count;

        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (exportSheet(sheet))
                {
                    successCount++;
                    continue;
                }

                errors.AddError("Sheet '{0} - {1}': export returned false.", sheet.SheetNumber, sheet.SheetName);
                logger.LogWarning("Sheet {SheetNumber}: export returned false", sheet.SheetNumber);
            }
            catch (Exception ex)
            {
                errors.AddError("Sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
                logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
            }

            break;
        }

        logger.LogInformation("Sheets: ok {Success}/{Total}", successCount, total);

        return new SheetExportBatchResult(successCount, total, errors);
    }



}
