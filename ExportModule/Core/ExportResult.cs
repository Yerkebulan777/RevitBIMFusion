namespace ExportModule.Core;

/// <summary>
/// Результат экспорта. Immutable — после создания поля не меняются.
/// </summary>
public class ExportResult
{
    public bool IsSuccess { get; }
    public string Message { get; } = string.Empty;
    public TimeSpan Duration { get; }
    public string OutputPath { get; } = string.Empty;

    private ExportResult(bool isSuccess, string message, TimeSpan duration, string outputPath)
    {
        IsSuccess = isSuccess;
        Message = message;
        Duration = duration;
        OutputPath = outputPath;
    }

    public static ExportResult Success(string outputPath, TimeSpan duration)
    {
        return new ExportResult(true, string.Empty, duration, outputPath);
    }

    public static ExportResult Failure(string message)
    {
        return new ExportResult(false, message, TimeSpan.Zero, string.Empty);
    }
}