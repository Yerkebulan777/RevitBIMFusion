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
        string path = Path.Combine(LogManager.LogsDirectory, command, model + " " + command + ".log");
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
            string archived = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, model + " " + command + " *.log"));
            Assert.Contains("first run", File.ReadAllText(archived), StringComparison.Ordinal);
        }
        finally
        {
            LogManager.Shutdown();
            LogManager.MinimumLevel = previous;
            File.Delete(path);
            string logs = Path.GetDirectoryName(path)!;
            foreach (string archived in Directory.Exists(logs) ? Directory.GetFiles(logs, model + " *.log") : [])
            {
                File.Delete(archived);
            }

            string folder = Path.GetDirectoryName(path)!;
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
    }
}
