namespace AutoDimensionModule.Core;

/// <summary>Итог выполнения команды авторазмеров.</summary>
public sealed record DimensionResult(bool IsSuccess, bool IsCancelled, string Message, bool IsPartial = false)
{
    public static DimensionResult Success() => new(true, false, string.Empty);

    public static DimensionResult Partial(string message) => new(false, false, message, true);

    public static DimensionResult Cancelled() => new(false, true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, false, message);
}
