namespace ExportModule.Core;

/// <summary>Результат экспорта. Immutable.</summary>
public sealed record ExportResult(bool IsSuccess, string Message, string OutputPath)
{
    /// <summary>Часть листов экспортирована, но есть ошибки. IsSuccess остаётся false: deliverable неполный,
    /// поэтому для wire-контракта (done/failed/cancelled) это Failed. IsPartial отличает partial от
    /// полного провала только ради уровня лога (WRN вместо ERR) и понятности сообщения.</summary>
    public bool IsPartial { get; init; }

    public static ExportResult Success(string outputPath) => new(true, string.Empty, outputPath);

    public static ExportResult Failure(string message) => new(false, message, string.Empty);

    public static ExportResult Partial(string message) => new(false, message, string.Empty) { IsPartial = true };
}
