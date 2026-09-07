using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DirectoryLocatorTests
{
    private const string SectionRoot = @"C:\proj\Bldg_AR";

    [Fact]
    public void GetRelativeSubfolderIsEmptyWhenRvtIsInSectionRoot()
    {
        string relative = DirectoryLocator.GetRelativeSubfolder(
            Path.Combine(SectionRoot, "file.rvt"),
            SectionRoot);

        Assert.Equal(string.Empty, relative);
    }

    [Fact]
    public void GetRelativeSubfolderMirrorsOneLevelUnderSection()
    {
        string relative = DirectoryLocator.GetRelativeSubfolder(
            Path.Combine(SectionRoot, "TowerA", "file.rvt"),
            SectionRoot);

        Assert.Equal("TowerA", relative);
    }

    [Fact]
    public void GetRelativeSubfolderMirrorsNestedFoldersUnderSection()
    {
        string relative = DirectoryLocator.GetRelativeSubfolder(
            Path.Combine(SectionRoot, "TowerA", "Phase1", "file.rvt"),
            SectionRoot);

        Assert.Equal(Path.Combine("TowerA", "Phase1"), relative);
    }

    [Fact]
    public void GetRelativeSubfolderIsEmptyWhenPathIsOutsideBase()
    {
        string relative = DirectoryLocator.GetRelativeSubfolder(
            @"C:\other\file.rvt",
            SectionRoot);

        Assert.Equal(string.Empty, relative);
    }

    [Fact]
    public void GetBaseDirectoryKeepsSectionRootWhenRvtIsInSubfolder()
    {
        string baseDirectory = DirectoryLocator.GetBaseDirectory(
            Path.Combine(SectionRoot, "TowerA", "file.rvt"),
            out string sectionName);

        Assert.Equal(SectionRoot, baseDirectory);
        Assert.Equal("ARC", sectionName);
    }
}
