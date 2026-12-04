using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public sealed class ClashLogTests
{
    [Fact]
    public void ActivateOpensTheClashLogOncePerModelAndReopensItWhenAnotherCommandTookTheLogger()
    {
        string model = Guid.NewGuid().ToString("N");
        const string otherCommand = "TESTCLASHOTHER";
        string clashFolder = Path.Combine(LogManager.LogsDirectory, ClashLog.CommandText);
        string otherFolder = Path.Combine(LogManager.LogsDirectory, otherCommand);
        LogLevel previous = LogManager.MinimumLevel;
        string? startupPath = null;
        try
        {
            LogManager.Shutdown();
            // The shared logger falls back to the add-in's start-up log; it is removed with the test's own files.
            startupPath = LogManager.ResolveLogger().FilePath;

            string first = ClashLog.Activate(model)!;

            Assert.Equal(clashFolder, Path.GetDirectoryName(first));
            Assert.Equal($"{model} {ClashLog.CommandText} pid-{System.Environment.ProcessId}.log", Path.GetFileName(first));

            // The panel sends many short requests: the same model keeps its file instead of starting one per request.
            Assert.Equal(first, ClashLog.Activate(model));

            // Another model gets a file of its own.
            string other = ClashLog.Activate(model + "B")!;
            Assert.Equal(clashFolder, Path.GetDirectoryName(other));
            Assert.NotEqual(first, other);

            // Another command took the shared logger: the log is reopened at the same path, the earlier file archived.
            LogManager.Initialize(model, otherCommand);
            string reopened = ClashLog.Activate(model)!;
            Assert.Equal(first, reopened);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, LogLevel.Information, "test", "clash entry", null);
            LogManager.Shutdown();
            Assert.Contains("clash entry", File.ReadAllText(reopened), StringComparison.Ordinal);
        }
        finally
        {
            LogManager.Shutdown();
            LogManager.MinimumLevel = previous;
            if (startupPath is not null)
            {
                File.Delete(startupPath);
            }
            Cleanup(clashFolder, model);
            Cleanup(otherFolder, model);
        }
    }

    private static void Cleanup(string folder, string model)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, model + "*.log"))
        {
            File.Delete(file);
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }
}
