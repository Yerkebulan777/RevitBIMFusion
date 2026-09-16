namespace AutoDimensionModule.Core;

/// <summary>Итог ручной команды Auto Dimension.</summary>
public sealed record DimensionResult(bool IsSuccess, bool IsCancelled, string Message, bool IsPartial = false)
{
    public static DimensionResult Success() => new(true, false, string.Empty);

    /// <summary>
    /// TX размеров закоммичена, часть результата применена.
    /// <see cref="IsSuccess"/> = true, иначе команда ленты вернёт <c>Result.Failed</c> и откатит группу транзакций.
    /// </summary>
    public static DimensionResult Partial(string message) => new(true, false, message, true);

    public static DimensionResult Cancelled() => new(false, true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, false, message);
}
