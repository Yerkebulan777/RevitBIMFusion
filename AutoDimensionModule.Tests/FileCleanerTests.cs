using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class FileCleanerTests
{
    [Fact]
    public void TryDeleteDirectoryDeletesUnlockedDirectory()
    {
        string directory = CreateTemporaryDirectory();
        var logger = new TestLogger();

        bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

        Assert.True(deleted);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void TryDeleteDirectoryLogsWarningWhenChildFileIsLocked()
    {
        string directory = CreateTemporaryDirectory();
        string filePath = Path.Combine(directory, "locked.jpg");
        File.WriteAllText(filePath, "image");
        var logger = new TestLogger();

        try
        {
            using var lockStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

            bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

            Assert.False(deleted);
            Assert.True(Directory.Exists(directory));
            Assert.Contains(LogLevel.Warning, logger.Levels);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TryDeleteDirectoryDoesNotThrowWhenChildIsReadOnly()
    {
        string directory = CreateTemporaryDirectory();
        string filePath = Path.Combine(directory, "readonly.tmp");
        File.WriteAllText(filePath, "x");
        File.SetAttributes(filePath, FileAttributes.ReadOnly);
        var logger = new TestLogger();

        try
        {
            bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

            Assert.False(deleted);
            Assert.True(Directory.Exists(directory));
            Assert.Contains(LogLevel.Warning, logger.Levels);
        }
        finally
        {
            File.SetAttributes(filePath, FileAttributes.Normal);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        return directory;
    }
}
