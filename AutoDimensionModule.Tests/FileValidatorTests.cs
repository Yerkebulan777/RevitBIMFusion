using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FileValidatorTests
{
    [Fact]
    public void IsFileReadySkipsAccessCheckForZeroLengthLockedFile()
    {
        string filePath = Path.GetTempFileName();
        var logger = new TestLogger();

        try
        {
            using var lockStream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

            bool isReady = FileValidator.IsFileReady(filePath, logger);

            Assert.False(isReady);
            Assert.DoesNotContain(LogLevel.Debug, logger.Levels);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public void IsFileReadyLogsAccessWarningForNonzeroLockedFile()
    {
        string filePath = Path.GetTempFileName();
        File.WriteAllText(filePath, "DWG");
        var logger = new TestLogger();

        try
        {
            using var lockStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

            bool isReady = FileValidator.IsFileReady(filePath, logger);

            Assert.False(isReady);
            Assert.Contains(LogLevel.Debug, logger.Levels);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
