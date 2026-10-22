using WorkerBridge.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class TaskFilePathResolverTests
{
    [Fact]
    public void AcceptsForwardSlashPathAndCanonicalizesIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rbf-{Guid.NewGuid():N}.xml");
        File.WriteAllText(path, "<taskFile />");
        string forward = path.Replace('\\', '/');

        try
        {
            Assert.True(SetTaskFile(forward, out string? resolved));
            Assert.Equal(Path.GetFullPath(forward), resolved);
        }
        finally
        {
            SetTaskFile(null, out _);
            File.Delete(path);
        }
    }

    [Fact]
    public void RejectsRelativePath()
    {
        try
        {
            Assert.False(SetTaskFile("tasks/task.xml", out _));
        }
        finally
        {
            SetTaskFile(null, out _);
        }
    }

    private static bool SetTaskFile(string? value, out string? resolved)
    {
        string? previous = Environment.GetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar);
        Environment.SetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar, value);

        try
        {
            bool found = TaskFilePathResolver.TryResolveEnvTaskFile(out resolved);
            Environment.SetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar, previous);
            return found;
        }
        catch
        {
            Environment.SetEnvironmentVariable(TaskFilePathResolver.TaskFileEnvVar, previous);
            throw;
        }
    }
}
