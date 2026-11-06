using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public sealed class LogManagerInitializationTests
{
    [Fact]
    public void StartupAndTaskLogsShareProcessIdentity()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTIDENTITY";
        string folder = Path.Combine(LogManager.LogsDirectory, command);
        string? startupPath = null;
        try
        {
            LogManager.Shutdown();
            startupPath = LogManager.ResolveLogger().FilePath;
            var match = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(startupPath), @"^RevitBIMFusion (pid-\d+)\.log$");
            Assert.True(match.Success);
            LogManager.Initialize(model, command);
            string taskPath = LogManager.ResolveLogger().FilePath;

            Assert.EndsWith(" " + match.Groups[1].Value + ".log", taskPath, StringComparison.Ordinal);
            LogManager.Shutdown();
            LogManager.Initialize(model, command);
            Assert.Equal(taskPath, LogManager.ResolveLogger().FilePath);
        }
        finally
        {
            LogManager.Shutdown();
            if (startupPath is not null)
            {
                File.Delete(startupPath);
            }
            Cleanup(folder, model);
        }
    }

    [Fact]
    public void LongModelNameKeepsPidWithinOriginalNameLength()
    {
        string model = new string('a', 130);
        const string command = "TESTLONG";
        string folder = Path.Combine(LogManager.LogsDirectory, command);
        try
        {
            LogManager.Initialize(model, command);
            AppLogger logger = LogManager.ResolveLogger();
            string fileName = Path.GetFileNameWithoutExtension(logger.FilePath);
            Assert.EndsWith($" pid-{System.Environment.ProcessId}", fileName, StringComparison.Ordinal);
            Assert.True(fileName.Length <= 100, $"Name is {fileName.Length} characters long.");
            logger.Write(DateTime.UtcNow, LogLevel.Information, "test", "diagnostic", null);
            LogManager.Shutdown();
            Assert.Contains("diagnostic", File.ReadAllText(logger.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            LogManager.Shutdown();
            foreach (string file in Directory.GetFiles(folder, "*.log"))
            {
                File.Delete(file);
            }
        }
    }

    [Theory]
    [InlineData("", 28)]
    [InlineData("Logs\\DWG", 12)]
    public void DeepDocumentsPathUsesFallbackDirectory(string relativeDirectory, int minNameLength)
    {
        using var temp = new TempDirectory();
        string deepRoot = Path.Combine("C:\\", new string('x', 225));
        string fallback = temp.Create();
        string chosen = LogManager.SelectLogRoot(deepRoot, relativeDirectory, fallback, minNameLength);
        Assert.Equal(fallback, chosen);
        Assert.Equal(@"C:\Documents\RevitBIMFusion", LogManager.SelectLogRoot(@"C:\Documents\RevitBIMFusion", relativeDirectory, fallback, minNameLength));
        string folder = Path.Combine(chosen, relativeDirectory);
        Directory.CreateDirectory(folder);
        string path = LogManager.ResolveAvailablePath(Path.Combine(folder, "pid-1234.log"), out StreamWriter? writer);
        Assert.NotNull(writer);
        writer.WriteLine("diagnostic");
        writer.Dispose();
        Assert.Contains("diagnostic", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void CleanupRemovesOnlyLogsOlderThanThreeDaysAcrossCommandsAndStartup()
    {
        using var temp = new TempDirectory();
        string root = temp.Create();
        string pdf = Path.Combine(root, "Logs", "PDF");
        string dim = Path.Combine(root, "Logs", "DIM");
        Directory.CreateDirectory(pdf);
        Directory.CreateDirectory(dim);
        string startup = Path.Combine(root, "RevitBIMFusion 20260101-010101.log");
        string oldStartup = Path.Combine(root, "RevitBIMFusion.log");
        string processStartup = Path.Combine(root, "RevitBIMFusion pid-100.log");
        string oldPdf = Path.Combine(pdf, "old.log");
        string oldDim = Path.Combine(dim, "old.log");
        string recent = Path.Combine(dim, "recent.log");
        string other = Path.Combine(pdf, "keep.txt");
        foreach (string path in new[] { startup, oldStartup, processStartup, oldPdf, oldDim, recent, other })
        {
            File.WriteAllText(path, "content");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(path == recent ? -2 : -4));
        }

        LogManager.CleanupLogs(root, 3);

        Assert.False(File.Exists(startup));
        Assert.False(File.Exists(oldStartup));
        Assert.False(File.Exists(processStartup));
        Assert.False(File.Exists(oldPdf));
        Assert.False(File.Exists(oldDim));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void AvailablePathDoesNotOverwriteExistingUnlockedLog()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "task.log");
        File.WriteAllText(path, "previous run");

        string actual = LogManager.ResolveAvailablePath(path, out StreamWriter? writer);
        writer?.Dispose();

        Assert.NotEqual(path, actual);
        Assert.Equal("previous run", File.ReadAllText(path));
    }

    [Fact]
    public void RepeatedInitializeStartsFreshLogForSameTask()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTINITIALIZE";
        string folder = Path.Combine(LogManager.LogsDirectory, command);
        LogLevel previous = LogManager.MinimumLevel;
        try
        {
            LogManager.Initialize(model, command);
            string path = LogManager.ResolveLogger().FilePath;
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
            string archived = Assert.Single(Directory.GetFiles(folder, model + " " + command + " *.log"), file => file != path);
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
        LogLevel previous = LogManager.MinimumLevel;
        try
        {
            LogManager.Initialize(model, command);
            string primary = LogManager.ResolveLogger().FilePath;
            LogManager.Shutdown();
            using (new FileStream(primary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                LogManager.Initialize(model, command);
                string actual = LogManager.ResolveLogger().FilePath;

                Assert.NotEqual(primary, actual);
                Assert.StartsWith(Path.GetFileNameWithoutExtension(primary) + " (", Path.GetFileName(actual), StringComparison.Ordinal);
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
