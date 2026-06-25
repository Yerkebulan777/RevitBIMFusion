using System.Globalization;
using System.Text;

namespace CommonUtils.Diagnostics;

/// <summary>Сборщик сообщений об ошибках. Заменяет ad-hoc StringBuilder-накопление.
/// Используется в ExportModule, но не зависит от Revit/API — чистая коллекция строк с InvariantCulture.</summary>
public sealed class ErrorCollector
{
    private readonly StringBuilder _errors = new();

    public bool HasErrors => Count > 0;
    public int Count { get; private set; }

    public void AddError(string message)
    {
        _ = _errors.AppendLine(message);
        Count++;
    }

    public void AddError(string format, params object?[] args)
    {
        // AppendFormat uses current culture by default — that means a Russian-locale
        // worker bot would format 1.5 as "1,5" inside error messages, which then
        // breaks downstream parsing in the orchestrator. Force InvariantCulture so
        // error strings are reproducible across machines.
        _ = _errors.AppendFormat(CultureInfo.InvariantCulture, format, args);
        _ = _errors.AppendLine();
        Count++;
    }

    public override string ToString() => _errors.ToString();

    /// <summary>Добавляет сводное сообщение перед всеми собранными ошибками.</summary>
    public string ToStringWithSummary(string summary)
    {
        return HasErrors
            ? summary + Environment.NewLine + _errors
            : summary;
    }
}
