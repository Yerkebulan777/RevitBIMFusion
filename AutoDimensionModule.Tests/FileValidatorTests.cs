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

    [Fact]
    public async Task VerifyFileWithRetryReturnsTruePromptlyWhenFileAppears()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"rbf-validator-{Guid.NewGuid():N}.pdf");
        var logger = new TestLogger();

        try
        {
            Task writerTask = Task.Run(async () =>
            {
                await Task.Delay(60);
                File.WriteAllText(filePath, "%PDF-1.4");
            });

            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool ready = FileValidator.VerifyFileWithRetry(filePath, logger);
            await writerTask;

            Assert.True(ready);
            Assert.InRange(elapsed.ElapsedMilliseconds, 0, 2_000);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
