using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.Globalization;
using System.Text;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Services;

/// <summary>Результат пакетного экспорта листов.</summary>
public sealed record SheetExportBatchResult(int TotalCount, int SuccessCount, bool IsFailed, StringBuilder Errors, int ErrorCount);

/// <summary>Словоформы действия для сообщения о неполном пакете листов (морфология PDF/DWG разная).</summary>
public sealed record BatchFailureSpec(string ActionLabel, string Verb, string DeferredAction);

/// <summary>
/// Пакетный экспорт листов.
/// </summary>
public sealed class SheetExportService(ILogger<SheetExportService> logger)
{
    /// <summary>Экспортирует листы и собирает ошибки. При первой ошибке — прерывание (нет частичного успеха).</summary>
    public SheetExportBatchResult ExportSheets(IReadOnlyCollection<SheetModel> sheets, Func<SheetModel, bool> exportSheet)
    {
        int errorCount = 0;
        int successCount = 0;
        bool isFailed = false;
        int total = sheets.Count;
        var errors = new StringBuilder();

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
                logger.LogError(ex, "Ошибка экспорта листа '{SheetNumber}'", sheet.SheetNumber);
                isFailed = true;
                break;
            }
        }

        return new SheetExportBatchResult(total, successCount, isFailed, errors, errorCount);
    }


    /// <summary>Сообщение «X из Y валидных листов» + details + причины (merge/перенос не выполняются).</summary>
    public static string BuildIncompleteBatchMessage(BatchFailureSpec spec, int successCount, int totalCount, string? details = null, StringBuilder? errors = null)
    {
        string summary = $"{spec.ActionLabel} — {spec.Verb} {successCount} из {totalCount} валидных листов ({spec.DeferredAction}).";

        if (details is not null)
        {
            summary += details;
        }

        return errors is { Length: > 0 } ? summary + Environment.NewLine + errors : summary;
    }


    internal static void AppendError(StringBuilder errors, ref int errorCount, string format, params object?[] args)
    {
        _ = errors.AppendFormat(CultureInfo.InvariantCulture, format, args);
        _ = errors.AppendLine();
        errorCount++;
    }
}
