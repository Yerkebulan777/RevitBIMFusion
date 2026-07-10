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
        int successCount = 0;
        int total = sheets.Count;
        var errors = new ErrorCollector();

        foreach (SheetModel sheet in sheets)
        {
            bool exported = false;

            try
            {
                exported = exportSheet(sheet);
            }
            catch (Exception ex)
            {
                errors.AddError("Sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
                logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
            }
            finally
            {
                if (exported)
                {
                    successCount++;
                }
            }

            if (!exported)
            {
                break;
            }
        }

        logger.LogInformation("Sheets: ok {Success}/{Total}", successCount, total);

        return new SheetExportBatchResult(successCount, total, errors);
    }



}
