using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public class LogManagerDiscardTests
{
    [Fact]
    public void ShutdownAndDiscardIfCleanDeletesFileWhenOnlyInformation() =>
        WithTaskLog(LogLevel.Information, LogManager.ShutdownAndDiscardIfClean, exists => Assert.False(exists));

    [Fact]
    public void ShutdownAndDiscardIfCleanKeepsFileWhenWarningLogged() =>
        WithTaskLog(LogLevel.Warning, LogManager.ShutdownAndDiscardIfClean, exists => Assert.True(exists));

    [Fact]
    public void ShutdownDoesNotDeleteEvenWhenClean() =>
        WithTaskLog(LogLevel.Information, LogManager.Shutdown, exists => Assert.True(exists));

    private static void WithTaskLog(LogLevel level, Action afterWrite, Action<bool> assertExists)
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string expected = ExpectedPath(model, command);

        try
        {
            LogManager.Initialize(model, command);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, level, "T", "msg", null);
            afterWrite();
            assertExists(File.Exists(expected));
        }
        finally
        {
            LogManager.Shutdown();
            if (File.Exists(expected))
            {
                File.Delete(expected);
            }
        }
    }

    private static string ExpectedPath(string model, string command)
    {
        string folder = Path.Combine(LogManager.LogsDirectory, command.ToUpperInvariant());
        string safeName = $"{model} {command}".GetSafeFileName();
        return Path.Combine(folder, safeName + ".log");
    }
}

[CollectionDefinition("LogManager", DisableParallelization = true)]
public class LogManagerCollection
{
}
