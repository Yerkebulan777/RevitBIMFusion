using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OutputFreshnessTests
{
    private const string Dwg = "*.dwg";
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenAnyDwgIsOlderThanSource() =>
        AssertManifest(false, (_, dir) => File.SetLastWriteTimeUtc(Path.Combine(dir, "Лист-ARC-2.dwg"), DateTime.UtcNow.AddDays(-3)));

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenDwgExceedsMaxAge() =>
        WithManifestSet((source, marker, dir) =>
        {
            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddDays(-40));
            File.SetLastWriteTimeUtc(Path.Combine(dir, "Лист-ARC-1.dwg"), DateTime.UtcNow.AddDays(-31));
            Assert.False(OutputFreshness.IsFreshWithManifest(source, marker, dir, Dwg, MaxAge));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IsFreshWithManifestReturnsFalseForMissingOrEmptyDirectory(bool createDirectory)
    {
        WithTemp(directory =>
        {
            string source = Path.Combine(directory, "model.rvt");
            string marker = Path.Combine(directory, ".marker");
            string dwgDirectory = Path.Combine(directory, "dwg");
            WriteFile(source, DateTime.UtcNow.AddDays(-2));
            File.WriteAllText(marker, string.Empty);
            if (createDirectory)
            {
                _ = Directory.CreateDirectory(dwgDirectory);
            }

            Assert.False(OutputFreshness.IsFreshWithManifest(source, marker, dwgDirectory, Dwg, MaxAge));
        });
    }

    [Fact]
    public void IsFreshWithManifestReturnsTrueWhenSetMatchesMarker() => AssertManifest(expected: true);

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenDwgWasDeleted() =>
        AssertManifest(false, (_, dir) => File.Delete(Path.Combine(dir, "Лист-ARC-2.dwg")));

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenExtraDwgAppeared() =>
        AssertManifest(false, (_, dir) => WriteFile(Path.Combine(dir, "Лист-ARC-3.dwg"), DateTime.UtcNow));

    [Fact]
    public void IsFreshWithManifestReturnsFalseForLegacyEmptyMarker() =>
        AssertManifest(false, (marker, _) => File.WriteAllText(marker, string.Empty));

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenSheetWasRenamedWithSameCount() =>
        AssertManifest(false, (_, dir) =>
        {
            File.Delete(Path.Combine(dir, "Лист-ARC-2.dwg"));
            WriteFile(Path.Combine(dir, "Лист-ARC-2-new.dwg"), DateTime.UtcNow);
        });

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenMarkerIsMissing() =>
        AssertManifest(false, (marker, _) => File.Delete(marker));

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenMarkerIsOlderThanSource() =>
        AssertManifest(false, (marker, _) => File.SetLastWriteTimeUtc(marker, DateTime.UtcNow.AddDays(-3)));

    [Fact]
    public void IsFreshWithManifestIgnoresNameCase() =>
        AssertManifest(true, (marker, _) => File.WriteAllLines(marker, ["ЛИСТ-ARC-1.DWG", "ЛИСТ-ARC-2.DWG"]));

    [Fact]
    public void IsFreshWithManifestReturnsFalseWhenMarkerIsLocked()
    {
        // Замок держится до конца теста: проверяем, что занятый маркер = «не свежо», а не исключение.
        WithManifestSet((source, marker, dir) =>
        {
            using var locked = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.False(OutputFreshness.IsFreshWithManifest(source, marker, dir, Dwg, MaxAge));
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

    [Fact]
    public void IsFreshReturnsFalseWhenOutputIsEmpty()
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string outputPath = Path.Combine(directory, "model.ifc");
            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));
            File.WriteAllText(outputPath, string.Empty);

            Assert.False(OutputFreshness.IsFresh(sourcePath, outputPath, MaxAge));
        });
    }

    private static void WriteFile(string path, DateTime lastWriteUtc)
    {
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    private static void AssertManifest(bool expected, Action<string, string>? mutate = null) =>
        WithManifestSet((source, marker, dir) =>
        {
            mutate?.Invoke(marker, dir);

            Assert.Equal(expected, OutputFreshness.IsFreshWithManifest(source, marker, dir, Dwg, MaxAge));
        });

    private static void WithManifestSet(Action<string, string, string> body)
    {
        WithTemp(directory =>
        {
            string sourcePath = Path.Combine(directory, "model.rvt");
            string dwgDirectory = Path.Combine(directory, "dwg");
            string marker = Path.Combine(dwgDirectory, ".marker");
            _ = Directory.CreateDirectory(dwgDirectory);

            WriteFile(sourcePath, DateTime.UtcNow.AddDays(-2));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-1.dwg"), DateTime.UtcNow.AddHours(-2));
            WriteFile(Path.Combine(dwgDirectory, "Лист-ARC-2.dwg"), DateTime.UtcNow.AddHours(-1));
            OutputFreshness.WriteManifest(marker, dwgDirectory, Dwg);

            body(sourcePath, marker, dwgDirectory);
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
