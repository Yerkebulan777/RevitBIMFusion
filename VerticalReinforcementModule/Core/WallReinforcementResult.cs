namespace VerticalReinforcementModule.Core;

/// <summary>Итог выполнения команды армирования стены.</summary>
public sealed record WallReinforcementResult(bool IsSuccess, bool IsCancelled, string Message)
{
    public static WallReinforcementResult Success() => new(true, false, string.Empty);

    public static WallReinforcementResult Cancelled() => new(false, true, string.Empty);

    public static WallReinforcementResult Failure(string message) => new(false, false, message);
}