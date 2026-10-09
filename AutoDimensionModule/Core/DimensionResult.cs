namespace AutoDimensionModule.Core;

/// <summary>Итог ручной команды Auto Dimension.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public static DimensionResult Success(string message = "") => new(true, message);

    public static DimensionResult Failure(string message) => new(false, message);
}
