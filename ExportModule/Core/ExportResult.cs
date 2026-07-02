namespace ExportModule.Core;

/// <summary>Результат экспорта. Immutable.</summary>
public sealed record ExportResult(bool IsSuccess, string Message, string OutputPath)
{
    /// <summary>Указывает на частичный экспорт при общем статусе ошибки.</summary>
    public bool IsPartial { get; init; }

    public static ExportResult Success(string outputPath) => new(true, string.Empty, outputPath);

    public static ExportResult Failure(string message) => new(false, message, string.Empty);

    public static ExportResult Partial(string message) => new(false, message, string.Empty) { IsPartial = true };
}
