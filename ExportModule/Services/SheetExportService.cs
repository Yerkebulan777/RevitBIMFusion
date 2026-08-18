using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;
using System.Text;

namespace ExportModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int TotalCount, int SuccessCount, bool IsFailed, StringBuilder Errors, int ErrorCount);

/// <summary>
/// Пакетный экспорт листов.
/// </summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Экспортирует листы и собирает ошибки. При первой ошибке — прерывание (нет частичного успеха).</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        bool isFailed = false;
        int total = sheets.Count;
        int successCount = 0;
        var errors = new StringBuilder();
        int errorCount = 0;

        foreach (SheetModel sheet in sheets)
        {
            try
            {
                if (!exportSheet(sheet))
                {
                    AppendError(errors, ref errorCount, "Sheet '{0}': export failed", sheet.SheetNumber);
                    logger.LogWarning("Sheet {SheetNumber}: export failed", sheet.SheetNumber);
                    isFailed = true;
                    break;
                }

                successCount++;
            }
            catch (Exception ex)
            {
                AppendError(errors, ref errorCount, "Sheet '{0}': {1}", sheet.SheetNumber, ex.Message);
                logger.LogWarning(ex, "Sheet {SheetNumber}: export failed", sheet.SheetNumber);
                isFailed = true;
                break;
            }
        }

        return new SheetExportBatchResult(total, successCount, isFailed, errors, errorCount);
    }


    /// <summary>
    /// Сообщение о неполном результате пакета листов: «X из Y валидных» + причина (merge/перенос не выполняются).
    /// Фрагменты текста передаются вызывающим — у PDF и DWG разная русская морфология.
    /// </summary>
    public static string BuildIncompleteBatchMessage(
        string actionLabel,
        string noneSucceededVerb,
        string partialVerb,
        string deferredAction,
        int successCount,
        int totalCount,
        IReadOnlyCollection<string>? missingItems = null,
        StringBuilder? errors = null,
        int errorCount = 0)
    {
        string summary = successCount == 0
            ? $"{actionLabel} — {noneSucceededVerb} из {totalCount} валидных."
            : $"{actionLabel} — {partialVerb} {successCount} из {totalCount} валидных листов ({deferredAction}).";

        if (missingItems is { Count: > 0 })
        {
            const int maxListed = 30;
            string missing = missingItems.Count <= maxListed
                ? string.Join(", ", missingItems)
                : string.Join(", ", missingItems.Take(maxListed)) + $" и ещё {missingItems.Count - maxListed}";
            summary += $" Не напечатаны: {missing}.";
        }

        return errorCount == 0 ? summary : summary + Environment.NewLine + errors;
    }


    private static void AppendError(StringBuilder errors, ref int errorCount, string format, params object?[] args)
    {
        _ = errors.AppendFormat(CultureInfo.InvariantCulture, format, args);
        _ = errors.AppendLine();
        errorCount++;
    }
}
