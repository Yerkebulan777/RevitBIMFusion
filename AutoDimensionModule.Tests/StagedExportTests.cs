using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AutoDimensionModule.Tests;

public class StagedExportTests
{
    [Fact]
    public void RunMovesFinishedFileToOutputPathAndLeavesNoStagingFolder()
    {
        WithTemp(directory =>
        {
            string outputPath = Path.Combine(directory, "model.ifc");

            bool succeeded = StagedExport.Run(outputPath, NullLogger.Instance, (folder, fileName) =>
                File.WriteAllText(Path.Combine(folder, fileName + ".ifc"), "finished"));

            Assert.True(succeeded);
            Assert.Equal("finished", File.ReadAllText(outputPath));
            Assert.Equal(outputPath, Assert.Single(Directory.GetFileSystemEntries(directory)));
        });
    }

    [Fact]
    public void RunLeavesOutputPathUntouchedWhenExportStops()
    {
        WithTemp(directory =>
        {
            string outputPath = Path.Combine(directory, "model.ifc");
            File.WriteAllText(outputPath, "previous");

            Assert.Throws<InvalidOperationException>(() =>
            {
                _ = StagedExport.Run(outputPath, NullLogger.Instance, (folder, fileName) =>
                {
                    File.WriteAllText(Path.Combine(folder, fileName + ".ifc"), "half");
                    throw new InvalidOperationException("export stopped");
                });
            });

            Assert.Equal("previous", File.ReadAllText(outputPath));
            Assert.Equal(outputPath, Assert.Single(Directory.GetFileSystemEntries(directory)));
        });
    }

    private static void WithTemp(Action<string> body)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion.Tests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        try
        {
            body(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
