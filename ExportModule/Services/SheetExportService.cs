using CommonUtils.Diagnostics;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int TotalCount, bool IsFailed, ErrorCollector Errors);

/// <summary>
/// Пакетный экспорт листов.
/// </summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Экспортирует листы и собирает ошибки.</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        bool isFailed = false;
        int total = sheets.Count;
        var errors = new ErrorCollector();

        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (!exportSheet(sheet))
                {
                    errors.AddError("Sheet '{0}': export failed", sheet.SheetName);
                    logger.LogWarning("Sheet '{0}': export failed", sheet.SheetName);
                    isFailed = true;
                    break;
                }
            }
            catch (Exception ex)
            {
                errors.AddError("Sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
                logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
                isFailed = true;
                break;
            }
        }

        return new SheetExportBatchResult(total, isFailed, errors);
    }



}
