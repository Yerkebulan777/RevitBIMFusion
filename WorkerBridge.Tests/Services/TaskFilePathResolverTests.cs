using System.IO;
using WorkerBridge.Services;
using Xunit;

namespace WorkerBridge.Tests.Services;

public sealed class TaskFilePathResolverTests
{
    [Fact]
    public void TryResolveCliTaskFileReturnsExistingXmlPath()
    {
        string taskFilePath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xml");
        File.WriteAllText(taskFilePath, "<task />");

        try
        {
            string[] args = ["Revit.exe", "/command", TaskFilePathResolver.DispatcherLiteral, taskFilePath];

            bool resolved = TaskFilePathResolver.TryResolveCliTaskFile(args, out string? resolvedPath);

            Assert.True(resolved);
            Assert.Equal(taskFilePath, resolvedPath);
        }
        finally
        {
            File.Delete(taskFilePath);
        }
    }

    [Theory]
    [InlineData()]
    [InlineData("Revit.exe")]
    [InlineData("Revit.exe", "/command")]
    [InlineData("Revit.exe", "/command", "PDF")]
    public void TryResolveCliTaskFileReturnsFalseForInvalidWorkerArgs(params string[] args)
    {
        bool resolved = TaskFilePathResolver.TryResolveCliTaskFile(args, out string? resolvedPath);

        Assert.False(resolved);
        Assert.Null(resolvedPath);
    }
}
