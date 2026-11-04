using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OutputFreshnessTests
{
    private const string Dwg = "*.dwg";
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
