using System.Text;

namespace ExportModule.Services;

/// <summary>
/// Collects error messages during export operations.
/// Replaces the ad-hoc StringBuilder errors pattern across processors.
/// </summary>
public sealed class ErrorCollector
{
    private readonly StringBuilder _errors = new();
    private int _errorCount;

    public bool HasErrors => _errorCount > 0;
    public int Count => _errorCount;

    public void AddError(string message)
    {
        _ = _errors.AppendLine(message);
        _errorCount++;
    }

    public void AddError(string format, params object?[] args)
    {
        _ = _errors.AppendFormat(format, args);
        _ = _errors.AppendLine();
        _errorCount++;
    }

    public override string ToString() => _errors.ToString();

    /// <summary>
    /// Prepends a summary message before all collected errors.
    /// </summary>
    public string ToStringWithSummary(string summary)
    {
        return HasErrors
            ? summary + Environment.NewLine + _errors
            : summary;
    }
}
