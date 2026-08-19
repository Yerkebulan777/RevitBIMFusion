namespace ColumnDimensionModule.Core;

/// <summary>Итог выполнения команды образмеривания колонн.</summary>
public sealed record ColumnDimensionResult(bool IsSuccess, bool IsCancelled, string Message)
{
    public static ColumnDimensionResult Success() => new(true, false, string.Empty);

    public static ColumnDimensionResult Cancelled() => new(false, true, string.Empty);

    public static ColumnDimensionResult Failure(string message) => new(false, false, message);
}
