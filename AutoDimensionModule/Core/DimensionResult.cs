namespace AutoDimensionModule.Core;

/// <summary>Итог выполнения команды авторазмеров.</summary>
public sealed record DimensionResult(bool IsSuccess, bool IsCancelled, string Message)
{
    public static DimensionResult Success() => new(true, false, string.Empty);

    public static DimensionResult Cancelled() => new(false, true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, false, message);
}
