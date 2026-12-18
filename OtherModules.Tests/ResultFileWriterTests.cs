using WorkerBridge.Core;
using Xunit;

namespace OtherModules.Tests;

public sealed class ResultFileWriterTests
{
    [Fact]
    public void WriteLeavesNoTemporaryFile()
    {
        using var temp = new TestSupport.TempDirectory();
        string path = Path.Combine(temp.Create(), "result.xml");

        ResultFileWriter.Write(path, ResultFile.Done("report.pdf"));

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.tmp"));
    }
}
