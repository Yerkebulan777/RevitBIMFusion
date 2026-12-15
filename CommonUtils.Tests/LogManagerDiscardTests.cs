using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace CommonUtils.Tests;

[Collection("LogManager")]
public class LogManagerDiscardTests
{
    [Fact]
    public void ShutdownDoesNotDeleteEvenWhenClean() =>
        WithTaskLog(LogLevel.Information, LogManager.Shutdown, Assert.True);

    [Theory]
    [InlineData(LogLevel.Information, false)]
    [InlineData(LogLevel.Error, true)]
    [InlineData(LogLevel.Critical, true)]
    public void DiscardCleanStartupLogRetainsErrors(LogLevel level, bool shouldExist)
    {
        LogManager.Shutdown();
        AppLogger logger = LogManager.ResolveLogger();
        try
        {
            logger.Write(DateTime.UtcNow, level, "T", "msg", null);

            LogManager.DiscardCleanStartupLog();

            Assert.Equal(shouldExist, File.Exists(logger.FilePath));
        }
        finally
        {
            LogManager.Shutdown();
            File.Delete(logger.FilePath);
        }
    }

    [Fact]
    public void DiscardCleanStartupLogRetainsTaskLog() =>
        WithTaskLog(LogLevel.Information, LogManager.DiscardCleanStartupLog, Assert.True);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscardCleanStartupLogDeletesOnlyCurrentProcessFile(bool useCollisionSuffix)
    {
        LogManager.Shutdown();
        string primaryPath = LogManager.ResolveLogger().FilePath;
        LogManager.DiscardCleanStartupLog();

        int otherPid = System.Environment.ProcessId == 1 ? 2 : 1;
        string otherPath = Path.Combine(Path.GetDirectoryName(primaryPath)!, $"RevitBIMFusion pid-{otherPid}.log");
        if (useCollisionSuffix)
        {
            Directory.CreateDirectory(primaryPath);
        }

        try
        {
            File.WriteAllText(otherPath, "Another process");
            string currentPath = LogManager.ResolveLogger().FilePath;
            string suffix = useCollisionSuffix ? " (1)" : string.Empty;
            Assert.Equal($"RevitBIMFusion pid-{System.Environment.ProcessId}{suffix}.log", Path.GetFileName(currentPath));
            Assert.True(File.Exists(currentPath));

            LogManager.DiscardCleanStartupLog();

            Assert.False(File.Exists(currentPath));
            Assert.Equal("Another process", File.ReadAllText(otherPath));
            Assert.Equal(useCollisionSuffix, Directory.Exists(primaryPath));
        }
        finally
        {
            LogManager.DiscardCleanStartupLog();
            File.Delete(otherPath);
            if (useCollisionSuffix)
            {
                Directory.Delete(primaryPath);
            }
        }
    }

    private static void WithTaskLog(LogLevel level, Action afterWrite, Action<bool> assertExists)
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string? expected = null;

        LogLevel previous = LogManager.MinimumLevel;
        try
        {
            LogManager.Initialize(model, command);
            expected = LogManager.ResolveLogger().FilePath;
            LogManager.ResolveLogger().Write(DateTime.UtcNow, level, "T", "msg", null);
            afterWrite();
            assertExists(File.Exists(expected));
        }
        finally
        {
            LogManager.Shutdown();
            LogManager.MinimumLevel = previous;
            if (expected is not null && File.Exists(expected))
            {
                File.Delete(expected);
            }

            string folder = Path.Combine(LogManager.LogsDirectory, command);
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
    }
}

[CollectionDefinition("LogManager", DisableParallelization = true)]
public class LogManagerCollection;
