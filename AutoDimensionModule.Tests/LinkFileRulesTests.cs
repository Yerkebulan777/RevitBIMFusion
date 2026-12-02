using RevitUtils.Helpers;
using Xunit;
using static RevitUtils.Helpers.LinkFileRules;

namespace AutoDimensionModule.Tests;

public sealed class LinkFileRulesTests
{
    private const string ReportPath = @"Z:\proj\AR.rvt";
    private static readonly Func<string, bool> Exists = _ => true;
    private static readonly Func<string, bool> Missing = _ => false;

    private static LinkEntry Link(string path, bool loaded) => new(path, path, loaded);

    [Fact]
    public void ReportPathMatchesExactlyIgnoringCaseAndSlashes()
    {
        LinkEntry[] links = [Link("z:/PROJ/ar.rvt", loaded: true)];

        Assert.Equal((Decision.Loaded, 0), Decide(links, ReportPath, "AR", Missing));
    }

    [Fact]
    public void UnloadedLinkIsLoadedOnlyWhenItsFileExists()
    {
        LinkEntry[] links = [Link(@"C:\other\KR.rvt", loaded: true), Link(ReportPath, loaded: false)];

        Assert.Equal((Decision.NeedsLoad, 1), Decide(links, ReportPath, "AR", Exists));
        Assert.Equal((Decision.FileNotFound, 1), Decide(links, ReportPath, "AR", Missing));
    }

    [Fact]
    public void SameNameUnderAnotherPathIsAMismatchAndNeverLoaded()
    {
        LinkEntry[] links = [Link(@"\\server\proj\AR.rvt", loaded: false)];

        Assert.Equal((Decision.PathMismatch, 0), Decide(links, ReportPath, "AR", Exists));
    }

    [Fact]
    public void LinkAbsentFromManageLinksSplitsOnTheFileOnDisk()
    {
        LinkEntry[] links = [Link(@"C:\other\KR.rvt", loaded: true)];

        Assert.Equal((Decision.NotInProject, -1), Decide(links, ReportPath, "AR", Exists));
        Assert.Equal((Decision.FileNotFound, -1), Decide(links, ReportPath, "AR", Missing));
    }

    [Fact]
    public void WithoutAPathTheNameDecidesAndALoadedCopyWins()
    {
        LinkEntry[] links = [Link(@"C:\a\AR.rvt", loaded: false), Link(@"C:\b\AR.rvt", loaded: true)];

        Assert.Equal((Decision.Loaded, 1), Decide(links, null, "ar", Missing));
        Assert.Equal((Decision.NeedsLoad, 0), Decide([links[0]], null, "AR", Exists));
        Assert.Equal((Decision.FileNotFound, 0), Decide([links[0]], null, "AR", Missing));
        Assert.Equal((Decision.NeedsLoad, 0), Decide([new LinkEntry(null, "AR.rvt", false)], null, "AR", Missing));
        Assert.Equal((Decision.NotInProject, -1), Decide(links, null, "KR", Exists));
        Assert.Equal((Decision.Unidentified, -1), Decide(links, " ", null, Exists));
    }

    [Fact]
    public void CloudLinkWithoutReportPathIsLoadedEvenThoughItIsNotOnDisk()
    {
        LinkEntry[] links = [new LinkEntry("BIM 360://proj/AR.rvt", "BIM 360://proj/AR.rvt", false)];

        Assert.Equal((Decision.NeedsLoad, 0), Decide(links, null, "AR", Missing));
    }

    [Theory]
    [InlineData(@"C:\a\AR.rvt", true)]
    [InlineData(@"\\server\a\AR.rvt", true)]
    [InlineData("BIM 360://proj/AR.rvt", false)]
    [InlineData("RSN://server/AR.rvt", false)]
    [InlineData("AR.rvt", false)]
    public void OnlyDriveAndNetworkSharePathsAreDiskPaths(string path, bool expected) =>
        Assert.Equal(expected, IsDiskPath(path));

    [Theory]
    [InlineData(@"Z:\proj\AR.rvt", "AR")]
    [InlineData("AR.RVT", "AR")]
    [InlineData("AR.v2", "AR.v2")]
    [InlineData("Z:/proj/a<b.rvt", "a<b")]
    public void ModelNameDropsFolderAndRvtExtensionOnly(string input, string expected) =>
        Assert.Equal(expected, GetModelName(input));
}
