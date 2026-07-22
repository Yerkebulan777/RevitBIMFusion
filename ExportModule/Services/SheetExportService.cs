using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int TotalCount, bool IsFailed, StringBuilder Errors, int ErrorCount);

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
        var errors = new StringBuilder();
        int errorCount = 0;

        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (!exportSheet(sheet))
                {
                    AppendError(errors, ref errorCount, "Sheet '{0}': export failed", sheet.SheetName);
                    logger.LogWarning("Sheet '{0}': export failed", sheet.SheetName);
                    isFailed = true;
                    break;
                }
            }
            catch (Exception ex)
            {
                AppendError(errors, ref errorCount, "Sheet '{0} - {1}': {2}", sheet.SheetNumber, sheet.SheetName, ex.Message);
                logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
                isFailed = true;
                break;
            }
        }

        return new SheetExportBatchResult(total, isFailed, errors, errorCount);
    }


    private static void AppendError(StringBuilder errors, ref int errorCount, string format, params object?[] args)
    {
        _ = errors.AppendFormat(CultureInfo.InvariantCulture, format, args);
        _ = errors.AppendLine();
        errorCount++;
    }
}
