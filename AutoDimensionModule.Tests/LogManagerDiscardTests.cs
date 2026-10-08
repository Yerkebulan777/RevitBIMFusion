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
        WithTaskLog(LogLevel.Information, LogManager.ShutdownAndDiscardIfClean, Assert.False);

    [Fact]
    public void ShutdownAndDiscardIfCleanDeletesFileWhenWarningLogged() =>
        WithTaskLog(LogLevel.Warning, LogManager.ShutdownAndDiscardIfClean, Assert.False);

    [Fact]
    public void ShutdownDoesNotDeleteEvenWhenClean() =>
        WithTaskLog(LogLevel.Information, LogManager.Shutdown, Assert.True);

    private static void WithTaskLog(LogLevel level, Action afterWrite, Action<bool> assertExists)
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string expected = ExpectedPath(model, command);

        LogLevel previous = LogManager.MinimumLevel;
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
            LogManager.MinimumLevel = previous;
            if (File.Exists(expected))
            {
                File.Delete(expected);
            }

            // Папка теста лежит в настоящих Documents\RevitBIMFusion\Logs: пустую не оставлять.
            string folder = Path.GetDirectoryName(expected)!;
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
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
public class LogManagerCollection;
