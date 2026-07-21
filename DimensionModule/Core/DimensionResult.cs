namespace DimensionModule.Core;

/// <summary>Результат авто-простановки размеров: успех означает, что расстановка завершилась без ошибок
/// (даже если ни одна цепочка не была создана — см. ChainsCreated).</summary>
public sealed record DimensionResult(bool IsSuccess, string Message, int ChainsCreated)
{
    public static DimensionResult Success(int chainsCreated) =>
        new(true, chainsCreated > 0
            ? $"Created {chainsCreated} dimension chain(s)."
            : "No exterior wall chains matched; nothing was dimensioned.", chainsCreated);

    public static DimensionResult Failure(string message) => new(false, message, 0);
}
