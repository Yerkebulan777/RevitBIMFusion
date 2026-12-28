using System.IO;
using RevitUtils.Helpers;
using Xunit;

namespace OtherModules.Tests;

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
        MakeFile("01_PROJECT", "III_VK", "01_RVT", "Old", "Copies", "VK.rvt");
        MakeFile("01_PROJECT", "Archive", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [report, host])));
    }

    [Fact]
    public void ReturnsBothCandidatesWhenTheModelNameIsAmbiguous()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string first = MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.rvt");
        string second = MakeFile("01_PROJECT", "III_OV", "01_RVT", "VK.rvt");

        string[] matches = LinkFileSearch.Find(null, "VK", [report]);
        Assert.Equal(2, matches.Length);
        Assert.Contains(first, matches);
        Assert.Contains(second, matches);
    }

    [Theory]
    [InlineData("3343_01_01_S1_VK01_01_M3", "III_4_VK")]
    [InlineData("3343_01_01_S1_AR01_01_M3", "III_1_AS")]
    [InlineData("3343_01_01_S1_EOM01_01_M3", "III_5_EM")]
    [InlineData("3343_01_03_S1_PS_01_M3", "III_6-2_PS")]
    public void SearchesOnlyTheSectionNamedByTheModel(string model, string folder)
    {
        string report = MakeFile("01_PROJECT", "X_BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", folder, "01_RVT", model + ".rvt");
        MakeFile("01_PROJECT", "III_2_KJ", "01_RVT", model + ".rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, model, [report])));
    }

    [Theory]
    [InlineData("Model")] // no section in the name
    [InlineData("3343_SS01")] // no folder of that section
    public void SearchesEverySectionWhenTheModelSectionHasNoFolder(string model)
    {
        string report = MakeFile("01_PROJECT", "X_BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", "III_2_KJ", "01_RVT", model + ".rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, model, [report])));
    }

    [Fact]
    public void KeepsTheDeepRvtSearchInAProjectWithoutTheModelSection()
    {
        string withSection = MakeFile("A", "01_PROJECT", "III_4_VK", "clashes.html");
        string withoutSection = MakeFile("B", "01_PROJECT", "III_2_KJ", "Host.rvt");
        string expected = MakeFile("B", "01_PROJECT", "III_2_KJ", "01_RVT", "stage", "copy", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [withSection, withoutSection])));
    }

    [Fact]
    public void SkipsRevitBackupFolders()
    {
        string report = MakeFile("01_PROJECT", "X_BIM", "clashes.html");
        MakeFile("01_PROJECT", "III_4_VK", "01_RVT", "Host_backup", "VK.rvt");

        Assert.Empty(LinkFileSearch.Find(null, "VK", [report]));
    }

    [Fact]
    public void FindsNestedModelsInAFolderWhoseNameContainsRvt()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", "III_OV", "Рабочие rvt модели", "Пятно_1", "Phase1", "OV.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "OV", [report])));
    }

    [Fact]
    public void SearchesOnlyRvtFoldersWhenTheModelNamesNoSection()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        MakeFile("01_PROJECT", "BIM", "Model.rvt");
        MakeFile("01_PROJECT", "III_VK", "models", "Model.rvt");
        MakeFile("01_PROJECT", "01_RVT", "Model.rvt");

        Assert.Empty(LinkFileSearch.Find(null, "Model", [report]));
    }

    [Fact]
    public void SearchesEverySubfolderOfTheModelSectionExceptHashOnes()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", "III_VK", "models", "stage", "VK.rvt");
        MakeFile("01_PROJECT", "III_VK", "#archive", "VK.rvt");
        MakeFile("01_PROJECT", "III_VK", "models", "#old", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [report])));
    }

    [Fact]
    public void RequiresTheExactProjectDirectoryName()
    {
        string host = MakeFile("01_PROJECT_COPY", "III_AS", "01_RVT", "Host.rvt");
        MakeFile("01_PROJECT_COPY", "III_VK", "01_RVT", "VK.rvt");

        Assert.Empty(LinkFileSearch.Find(null, "VK", [host]));
    }

    [Fact]
    public void SkipsBranchesWithHashInADirectoryName()
    {
        string report = MakeFile("01_PROJECT", "BIM", "clashes.html");
        string oldReport = MakeFile("#OldProject", "01_PROJECT", "BIM", "clashes.html");
        string expected = MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.rvt");
        MakeFile("#OldProject", "01_PROJECT", "III_VK", "01_RVT", "VK.rvt");
        MakeFile("01_PROJECT", "#OldVK", "01_RVT", "VK.rvt");
        MakeFile("01_PROJECT", "III_VK", "01_RVT#Old", "VK.rvt");
        MakeFile("01_PROJECT", "III_VK", "01_RVT", "#Old", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(null, "VK", [report, oldReport])));
    }

    [Fact]
    public void SkipsAnExplicitPathInsideAnIgnoredFolder()
    {
        string archived = MakeFile("01_PROJECT", "III_VK", "01_RVT", "#Old", "VK.rvt");

        Assert.Empty(LinkFileSearch.Find(archived, "VK", []));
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

    [Fact]
    public void SearchesByNameWhenTheReportPathIsNotOnADisk()
    {
        string host = MakeFile("01_PROJECT", "III_AS", "01_RVT", "Host.rvt");
        string expected = MakeFile("01_PROJECT", "III_VK", "01_RVT", "VK.rvt");

        Assert.Equal(expected, Assert.Single(LinkFileSearch.Find(@"\01_PROJECT\VK.rvt", "VK", [host])));
    }

    [Fact]
    public void MapsNetworkDrivesToTheirShareAndKeepsOtherPaths()
    {
        Assert.Equal(_directory.FullName, LinkFileSearch.ToUncPath(_directory.FullName));
        Assert.Equal(@"\\server\share\VK.rvt", LinkFileSearch.ToUncPath(@"\\server\share\VK.rvt"));
        foreach (DriveInfo drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Network))
        {
            Assert.StartsWith(@"\\", LinkFileSearch.ToUncPath(drive.Name + "VK.rvt"));
        }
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
