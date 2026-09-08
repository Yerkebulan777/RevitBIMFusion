using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OutputFreshnessTests
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    [Fact]
    public void AreAllFreshReturnsTrueWhenAllDwgAreFresh()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string dwgDirectory = Path.Combine(directory, "dwg");
            _ = Directory.CreateDirectory(dwgDirectory);

            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-1.dwg"), DateTime.UtcNow.AddHours(-1));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-2.dwg"), DateTime.UtcNow.AddHours(-2));

            Assert.True(OutputFreshness.AreAllFresh(sourcePath, dwgDirectory, "*.dwg", MaxAge));
        });
    }

    [Fact]
    public void AreAllFreshReturnsFalseWhenDirectoryIsMissing()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));

            Assert.False(OutputFreshness.AreAllFresh(
                sourcePath,
                Path.Combine(directory, "missing"),
                "*.dwg",
                MaxAge));
        });
    }

    [Fact]
    public void AreAllFreshReturnsFalseWhenNoDwgFiles()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string dwgDirectory = Path.Combine(directory, "dwg");
            _ = Directory.CreateDirectory(dwgDirectory);

            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));
            WriteFile(Path.Combine(dwgDirectory, "readme.txt"), DateTime.UtcNow);

            Assert.False(OutputFreshness.AreAllFresh(sourcePath, dwgDirectory, "*.dwg", MaxAge));
        });
    }

    [Fact]
    public void AreAllFreshReturnsFalseWhenAnyDwgIsStale()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string dwgDirectory = Path.Combine(directory, "dwg");
            _ = Directory.CreateDirectory(dwgDirectory);

            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-1));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-1.dwg"), DateTime.UtcNow);
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-2.dwg"), DateTime.UtcNow.AddDays(-3));

            Assert.False(OutputFreshness.AreAllFresh(sourcePath, dwgDirectory, "*.dwg", MaxAge));
        });
    }

    [Fact]
    public void AreAllFreshReturnsFalseWhenDwgIsOlderThanMaxAge()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string dwgDirectory = Path.Combine(directory, "dwg");
            _ = Directory.CreateDirectory(dwgDirectory);

            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-40));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-1.dwg"), DateTime.UtcNow.AddDays(-31));

            Assert.False(OutputFreshness.AreAllFresh(sourcePath, dwgDirectory, "*.dwg", MaxAge));
        });
    }

    [Fact]
    public void IsFreshReturnsFalseWhenOutputIsMissing()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));

            Assert.False(OutputFreshness.IsFresh(
                sourcePath,
                Path.Combine(directory, "missing.pdf"),
                MaxAge));
        });
    }

    private static void WriteFile(string path, DateTime lastWriteUtc)
    {
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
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
