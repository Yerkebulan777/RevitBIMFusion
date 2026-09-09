using System.Xml.Linq;
using WorkerBridge.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class WorkerResultFileWriterTests
{
    [Fact]
    public void WriteIncludesTemporaryDirectoryPath()
    {
        string directory = CreateTemporaryDirectory();
        string resultPath = Path.Combine(directory, "result.xml");
        string temporaryDirectoryPath = Path.Combine(Path.GetTempPath(), $"RBF-{Guid.NewGuid():N}");
        var result = ResultFile.Done("output.pdf") with { TemporaryDirectoryPath = temporaryDirectoryPath };

        try
        {
            ResultFileWriter.Write(resultPath, result);

            XDocument document = XDocument.Load(resultPath);
            Assert.Equal(temporaryDirectoryPath, document.Root?.Element("temporaryDirectoryPath")?.Value);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WriteOmitsTemporaryDirectoryPathWhenNotAllocated()
    {
        string directory = CreateTemporaryDirectory();
        string resultPath = Path.Combine(directory, "result.xml");

        try
        {
            ResultFileWriter.Write(resultPath, ResultFile.Done("output.pdf"));

            XDocument document = XDocument.Load(resultPath);
            Assert.Null(document.Root?.Element("temporaryDirectoryPath"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        return Directory.CreateDirectory(directory).FullName;
    }
}
