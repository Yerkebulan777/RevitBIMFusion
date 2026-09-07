using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class AppLoggerTests
{
    [Fact]
    public void HadWarningOrErrorIsFalseAfterInformationOnly()
    {
        using var logger = new AppLogger(TempLogPath());
        logger.Write(DateTime.UtcNow, LogLevel.Information, "T", "ok", null);
        Assert.False(logger.HadWarningOrError);
    }

    [Theory]
    [InlineData(LogLevel.Warning)]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.Critical)]
    public void HadWarningOrErrorIsTrueAfterSevereLevel(LogLevel level)
    {
        using var logger = new AppLogger(TempLogPath());
        logger.Write(DateTime.UtcNow, level, "T", "diag", null);
        Assert.True(logger.HadWarningOrError);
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
