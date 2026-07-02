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
        // InvariantCulture сохраняет формат ошибок одинаковым на всех машинах.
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
