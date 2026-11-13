using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using CommonUtils.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public sealed class LogManagerFailureTests
{
    [Fact]
    public void CleanupContinuesAfterInaccessibleCommandFolder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempDirectory();
        string root = temp.Create();
        string logs = Path.Combine(root, "Logs");
        Directory.CreateDirectory(Path.Combine(logs, "ONE"));
        Directory.CreateDirectory(Path.Combine(logs, "TWO"));
        string[] folders = Directory.GetDirectories(logs);
        string oldLog = Path.Combine(folders[1], "old.log");
        File.WriteAllText(oldLog, "old");
        File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddDays(-4));

        var blocked = new DirectoryInfo(folders[0]);
        DirectorySecurity denied = blocked.GetAccessControl();
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!,
            FileSystemRights.ListDirectory, AccessControlType.Deny);
        denied.AddAccessRule(rule);
        try
        {
            blocked.SetAccessControl(denied);
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(blocked.FullName));

            LogManager.CleanupLogs(root, 3);

            Assert.False(File.Exists(oldLog));
        }
        finally
        {
            denied.RemoveAccessRule(rule);
            blocked.SetAccessControl(denied);
        }
    }

    [Fact]
    public void ShutdownSurvivesLogCloseFailure()
    {
        LogManager.Shutdown();
        var writer = new FailingWriter();
        var logger = new AppLogger("unused.log", writer);
        FieldInfo field = typeof(LogManager).GetField("_logger", BindingFlags.NonPublic | BindingFlags.Static)!;
        field.SetValue(null, logger);

        LogManager.Shutdown();

        Assert.Null(field.GetValue(null));
        Assert.True(writer.CloseAttempted);
    }

    private sealed class FailingWriter() : StreamWriter(new MemoryStream())
    {
        public bool CloseAttempted { get; private set; }

        protected override void Dispose(bool disposing)
        {
            CloseAttempted = true;
            throw new IOException("Simulated log close failure.");
        }
    }
}
