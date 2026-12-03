using System.IO;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LinkFileSearchTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    [Fact]
    public void FindsAnExactModelNameInAnotherProjectDiscipline()
    {
        string report = MakeFile("01_PROJECT", "BIM", "Reports", "clashes.html");
        string host = MakeFile("01_PROJECT", "III_AS", "01_RVT", "Host.rvt");
        string expected = MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.rvt");
        MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.0001.rvt");
        MakeFile("01_PROJECT", "Archive", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [report, host])));
    }

    [Fact]
    public void ReturnsBothCandidatesWhenTheModelNameIsAmbiguous()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string first = MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.rvt");
        string second = MakeFile("01_PROJECT", "other", "01_RVT", "VK.rvt");

        string[] matches = LinkFileSearch.Find(null, "VK", [report]);
        Assert.Equal(2, matches.Length);
        Assert.Contains(first, matches);
        Assert.Contains(second, matches);
    }

    [Fact]
    public void SearchesOtherProjectFoldersWhenThereIsNoMatchInModelFolders()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", "custom", "models", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [report])));
    }

    [Fact]
    public void TreatsAFullReportPathAsTheModelIdentity()
    {
        string host = MakeFile("project", "Host.rvt");
        string expected = MakeFile("named_in_report", "VK.rvt");
        MakeFile("project", "VK.rvt");
        string missing = Path.Combine(_directory.FullName, "missing", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(expected, "VK", [host])));
        Assert.Empty(LinkFileSearch.Find(missing, "VK", [host]));
    }

    public void Dispose() => _directory.Delete(recursive: true);

    private string MakeFile(params string[] parts)
    {
        string path = Path.Combine(_directory.FullName, Path.Combine(parts));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }
}
