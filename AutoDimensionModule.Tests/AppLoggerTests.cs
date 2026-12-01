using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public sealed class AppLoggerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Warning)]
    public void HadErrorIsFalseWithoutError(LogLevel level)
    {
        using var logger = new AppLogger(TempLogPath(), null);
        logger.Write(DateTime.UtcNow, level, "T", "ok", null);
        Assert.False(logger.HadError);
    }

    [Theory]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.Critical)]
    public void HadErrorIsTrueAfterError(LogLevel level)
    {
        using var logger = new AppLogger(TempLogPath(), null);
        logger.Write(DateTime.UtcNow, level, "T", "diag", null);
        Assert.True(logger.HadError);
    }

    [Fact]
    public void WriteSkipsBelowMinimumLevel()
    {
        LogLevel previous = LogManager.MinimumLevel;
        string path = TempLogPath();
        try
        {
            LogManager.MinimumLevel = LogLevel.Information;
            var logger = new AppLogger(path, null);
            logger.Write(DateTime.UtcNow, LogLevel.Debug, "T", "hidden", null);
            logger.Write(DateTime.UtcNow, LogLevel.Information, "T", "visible", null);
            logger.Dispose();
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("hidden", text, StringComparison.Ordinal);
            Assert.Contains("visible", text, StringComparison.Ordinal);
        }
        finally
        {
            LogManager.MinimumLevel = previous;
        }
    }

    [Fact]
    public void WriteKeepsDebugWhenMinimumIsDebug()
    {
        LogLevel previous = LogManager.MinimumLevel;
        string path = TempLogPath();
        try
        {
            LogManager.MinimumLevel = LogLevel.Debug;
            var logger = new AppLogger(path, null);
            logger.Write(DateTime.UtcNow, LogLevel.Debug, "T", "detail", null);
            logger.Dispose();
            string text = File.ReadAllText(path);
            Assert.Contains("detail", text, StringComparison.Ordinal);
            Assert.Contains(" DBG ", text, StringComparison.Ordinal);
        }
        finally
        {
            LogManager.MinimumLevel = previous;
        }
    }

    private string TempLogPath() => Path.Combine(_temp.Create(), "task.log");
}
