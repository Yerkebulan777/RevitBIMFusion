using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class AppLoggerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Warning)]
    public void HadErrorIsFalseWithoutError(LogLevel level)
    {
        using var logger = new AppLogger(TempLogPath());
        logger.Write(DateTime.UtcNow, level, "T", "ok", null);
        Assert.False(logger.HadError);
    }

    [Theory]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.Critical)]
    public void HadErrorIsTrueAfterError(LogLevel level)
    {
        using var logger = new AppLogger(TempLogPath());
        logger.Write(DateTime.UtcNow, level, "T", "diag", null);
        Assert.True(logger.HadError);
    }

    private string TempLogPath() => Path.Combine(_temp.Create(), "task.log");
}
