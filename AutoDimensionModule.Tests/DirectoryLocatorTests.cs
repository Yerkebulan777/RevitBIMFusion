using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DirectoryLocatorTests
{
    private const string SectionRoot = @"C:\proj\Bldg_AR";

    [Theory]
    [InlineData("file.rvt", "")]
    [InlineData("TowerA/file.rvt", "TowerA")]
    [InlineData("TowerA/Phase1/file.rvt", "TowerA")]
    public void GetBaseDirectoryReturnsRelativeSubfolderUnderSection(string rvtUnderSection, string expectedRelative)
    {
        string rvtPath = Path.Combine(SectionRoot, rvtUnderSection.Replace('/', Path.DirectorySeparatorChar));
        string baseDirectory = DirectoryLocator.GetBaseDirectory(
            rvtPath,
            out string sectionName,
            out string relativeSubfolder);

        Assert.Equal(SectionRoot, baseDirectory);
        Assert.Equal("ARC", sectionName);
        Assert.Equal(expectedRelative.Replace('/', Path.DirectorySeparatorChar), relativeSubfolder);
    }

    [Theory]
    [InlineData(@"C:\proj\NoSection\TowerA\file.rvt")]
    [InlineData(@"C:\work\My_AR_Archive\TowerA\file.rvt")]
    public void GetBaseDirectoryUsesFileFolderWhenNoSectionKey(string rvtPath)
    {
        string fileFolder = Path.GetDirectoryName(rvtPath)!;

        string baseDirectory = DirectoryLocator.GetBaseDirectory(
            rvtPath,
            out string sectionName,
            out string relativeSubfolder);

        Assert.Equal(fileFolder, baseDirectory);
        Assert.Equal("BIM", sectionName);
        Assert.Equal(string.Empty, relativeSubfolder);
    }
}
