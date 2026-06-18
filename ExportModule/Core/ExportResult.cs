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
    public int SheetsCount { get; }
    public int ErrorsCount { get; }
    public long OutputSizeBytes { get; }

    private ExportResult(
        bool isSuccess,
        string message,
        TimeSpan duration,
        string outputPath,
        int sheetsCount = 0,
        int errorsCount = 0,
        long outputSizeBytes = 0)
    {
        IsSuccess = isSuccess;
        Message = message;
        Duration = duration;
        OutputPath = outputPath;
        SheetsCount = sheetsCount;
        ErrorsCount = errorsCount;
        OutputSizeBytes = outputSizeBytes;
    }

    public static ExportResult Success(string outputPath, TimeSpan duration,
        int sheetsCount = 0, long outputSizeBytes = 0)
    {
        return new ExportResult(true, string.Empty, duration, outputPath,
            sheetsCount, 0, outputSizeBytes);
    }

    public static ExportResult Failure(string message,
        int sheetsCount = 0, int errorsCount = 0)
    {
        return new ExportResult(false, message, TimeSpan.Zero, string.Empty,
            sheetsCount, errorsCount);
    }
}
