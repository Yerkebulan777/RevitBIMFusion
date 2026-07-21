namespace DimensionModule.Core;

/// <summary>Результат простановки размеров: успех означает, что обе цепочки (оси, стены) созданы.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public static DimensionResult Success() => new(true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, message);
}
