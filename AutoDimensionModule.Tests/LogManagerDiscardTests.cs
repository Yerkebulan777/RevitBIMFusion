using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public class LogManagerDiscardTests
{
    [Theory]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Warning)]
    public void ShutdownAndDiscardIfCleanKeepsFile(LogLevel level) =>
        WithTaskLog(level, LogManager.ShutdownAndDiscardIfClean, Assert.True);

    [Fact]
    public void ShutdownDoesNotDeleteEvenWhenClean() =>
        WithTaskLog(LogLevel.Information, LogManager.Shutdown, Assert.True);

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
