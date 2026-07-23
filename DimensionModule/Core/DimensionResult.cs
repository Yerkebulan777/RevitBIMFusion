namespace DimensionModule.Core;

/// <summary>Результат автоматической простановки размеров на плане.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public static DimensionResult Success() => new(true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, message);
}
