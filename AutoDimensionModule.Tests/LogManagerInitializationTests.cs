using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public sealed class LogManagerInitializationTests
{
    [Fact]
    public void RepeatedInitializeStartsFreshLogForSameTask()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTINITIALIZE";
        string folder = Path.Combine(LogManager.LogsDirectory, command);
        string path = Path.Combine(folder, model + " " + command + ".log");
        LogLevel previous = LogManager.MinimumLevel;
        try
        {
            LogManager.Initialize(model, command);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, LogLevel.Error, "T", "first run", null);

            LogManager.Initialize(model, command);
            AppLogger logger = LogManager.ResolveLogger();
            logger.Write(DateTime.UtcNow, LogLevel.Information, "T", "second run", null);

            Assert.False(logger.HadError);
            LogManager.Shutdown();
            string text = File.ReadAllText(path);
            Assert.Contains("second run", text, StringComparison.Ordinal);
            Assert.DoesNotContain("first run", text, StringComparison.Ordinal);
            Assert.False(logger.HadError);
            string archived = Assert.Single(Directory.GetFiles(folder, model + " " + command + " *.log"));
            Assert.Contains("first run", File.ReadAllText(archived), StringComparison.Ordinal);
        }
        finally
        {
            LogManager.Shutdown();
            LogManager.MinimumLevel = previous;
            Cleanup(folder, model);
        }
    }

    [Fact]
    public void BusyLogFallsBackToSuffixedFile()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTBUSY";
        string folder = Path.Combine(LogManager.LogsDirectory, command);
        string primary = Path.Combine(folder, model + " " + command + ".log");
        LogLevel previous = LogManager.MinimumLevel;
        try
        {
            _ = Directory.CreateDirectory(folder);
            using (new FileStream(primary, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                LogManager.Initialize(model, command);
                string actual = LogManager.ResolveLogger().FilePath;

                Assert.NotEqual(primary, actual);
                Assert.StartsWith(model + " " + command + " (", Path.GetFileName(actual), StringComparison.Ordinal);
            }
        }
        finally
        {
            LogManager.Shutdown();
            LogManager.MinimumLevel = previous;
            Cleanup(folder, model);
        }
    }

    private static void Cleanup(string folder, string model)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, model + " *.log"))
        {
            File.Delete(file);
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }
}
