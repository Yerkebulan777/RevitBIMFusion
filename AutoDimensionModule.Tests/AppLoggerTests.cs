using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class AppLoggerTests
{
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

    [Fact]
    public void FilePathMatchesConstructorArgument()
    {
        string path = TempLogPath();
        using var logger = new AppLogger(path);
        Assert.Equal(path, logger.FilePath);
    }

    private static string TempLogPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"RBF-LogTests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        return Path.Combine(dir, "task.log");
    }
}
