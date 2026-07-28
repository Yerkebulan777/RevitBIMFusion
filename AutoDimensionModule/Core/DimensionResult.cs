using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Core;

/// <summary>Результат автоматической простановки размеров на плане.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public static DimensionResult Success() => new(true, string.Empty);

    public static DimensionResult Success(ILogger logger, string message)
    {
        logger.LogInformation(message);
        return Success();
    }

    public static DimensionResult Failure(string message) => new(false, message);

    public static DimensionResult Failure(string message, ILogger logger, LogLevel logLevel = LogLevel.Warning)
    {
        logger.Log(logLevel, message);
        return Failure(message);
    }

    public static DimensionResult Failure(string message, ILogger logger, Exception exception)
    {
        logger.LogError(exception, message);
        return Failure(message);
    }
}
