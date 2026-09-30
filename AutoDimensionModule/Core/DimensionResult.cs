namespace AutoDimensionModule.Core;

/// <summary>Итог ручной команды Auto Dimension.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message, bool IsPartial = false)
{
    public static DimensionResult Success() => new(true, string.Empty);

    /// <summary>
    /// TX размеров закоммичена, часть результата применена.
    /// <see cref="IsSuccess"/> = true, иначе команда ленты вернёт <c>Result.Failed</c> и откатит группу транзакций.
    /// </summary>
    public static DimensionResult Partial(string message) => new(true, message, true);

    public static DimensionResult Failure(string message) => new(false, message);
}
