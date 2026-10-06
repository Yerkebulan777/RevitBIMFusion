using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DirectoryLocatorTests
{
    // Корень диска текущей ОС: C:\ на Windows, / на Linux — пути разбирает Path той же ОС.
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;
    private static readonly string SectionRoot = Under("proj/Bldg_AR");

    [Theory]
    [InlineData("file.rvt", null)]
    [InlineData("TowerA/file.rvt", null)]
    [InlineData("TowerA/Phase1/file.rvt", null)]
    [InlineData("01_RVT/file.rvt", null)]
    [InlineData("01_RVT/Пятно_1/file.rvt", "Пятно_1")]
    [InlineData("01_RVT/Пятно_1/Phase1/file.rvt", "Пятно_1")]
    public void GetBaseDirectoryReturnsRelativeSubfolderUnderSection(string rvtUnderSection, string? expectedRelative)
    {
        string rvtPath = Path.Combine(SectionRoot, Native(rvtUnderSection));
        string baseDirectory = DirectoryLocator.GetBaseDirectory(
            rvtPath,
            out string sectionName,
            out string? relativeSubfolder);

        Assert.Equal(SectionRoot, baseDirectory);
        Assert.Equal("ARC", sectionName);
        Assert.Equal(expectedRelative is null ? null : Native(expectedRelative), relativeSubfolder);
    }

    [Theory]
    [InlineData("proj/NoSection/TowerA/file.rvt")]
    [InlineData("work/My_AR_Archive/TowerA/file.rvt")]
    public void GetBaseDirectoryUsesFileFolderWhenNoSectionKey(string rvtUnderRoot)
    {
        string rvtPath = Under(rvtUnderRoot);
        string fileFolder = Path.GetDirectoryName(rvtPath)!;

        string baseDirectory = DirectoryLocator.GetBaseDirectory(
            rvtPath,
            out string sectionName,
            out string? relativeSubfolder);

        Assert.Equal(fileFolder, baseDirectory);
        Assert.Equal("BIM", sectionName);
        Assert.Null(relativeSubfolder);
    }

    private static string Under(string relative) => Path.Combine(Root, Native(relative));

    private static string Native(string relative) => relative.Replace('/', Path.DirectorySeparatorChar);
}
