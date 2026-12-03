namespace WorkerBridge.Core;

public enum ResultStatus
{
    Done,
    Failed,
}

public sealed record TaskFile
{
    public string CommandText { get; init; } = string.Empty;

    public string FilePath { get; init; } = string.Empty;

    public string ResultFilePath { get; init; } = string.Empty;

    public string OutputDirectory { get; init; } = string.Empty;

    public bool ReplaceForeignDimensions { get; init; }

    public bool LargestViewOnly { get; init; }

    /// <summary>Номер пакета (ПЧ) для FAMVAL; 0 — взять из настроек валидации.</summary>
    public int PackageNumber { get; init; }

}

public sealed record ResultFile
{
    public ResultStatus Status { get; init; } = ResultStatus.Failed;

    public string? ErrorMessage { get; init; }

    public string? WarningMessage { get; init; }

    public string? ErrorDetails { get; init; }

    public string? OutputFiles { get; init; }

    public long? ExecutionTimeMilliseconds { get; init; }

    public static ResultFile Done(string outputFiles, string? warningMessage = null) =>
        new() { Status = ResultStatus.Done, OutputFiles = outputFiles, WarningMessage = warningMessage };

    public static ResultFile Failed(string errorMessage) => new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage };

    public static ResultFile Failed(string errorMessage, string errorDetails) => new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage, ErrorDetails = errorDetails };

}
