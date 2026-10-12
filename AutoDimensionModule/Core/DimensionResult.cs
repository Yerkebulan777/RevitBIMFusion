namespace AutoDimensionModule.Core;

/// <summary>Итог ручной команды Auto Dimension.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message);
