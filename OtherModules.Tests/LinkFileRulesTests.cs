using RevitUtils.Helpers;
using Xunit;
using static RevitUtils.Helpers.LinkFileRules;

namespace OtherModules.Tests;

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SameNameUnderAnotherPathIsAPathMismatch(bool loaded)
    {
        LinkEntry[] links = [Link(@"\\server\proj\AR.rvt", loaded)];

        Assert.Equal((Decision.PathMismatch, 0), Decide(links, ReportPath, "AR", Exists));
        // The report file being gone changes nothing: the other file is still not the one asked for.
        Assert.Equal((Decision.PathMismatch, 0), Decide(links, ReportPath, "AR", Missing));
    }

    [Fact]
    public void ANestedSameNameLinkIsNoPathMismatch()
    {
        LinkEntry nested = new(null, "AR", true) { TypeName = "AR.rvt", IsNested = true };

        Assert.Equal((Decision.NotInProject, -1), Decide([nested], ReportPath, "AR", Exists));
    }

    [Fact]
    public void OnlyASameNameLinkFromNoReportFolderIsAnOtherFolderCopy()
    {
        string[] reportPaths = [@"C:\k1\AR.rvt", "C:/k2/ar.rvt", "BIM 360://project/KR.rvt"];

        Assert.True(IsOtherFolderCopy(Link(@"C:\old\AR.rvt", loaded: false), reportPaths));
        Assert.False(IsOtherFolderCopy(Link(@"C:\K2\AR.rvt", loaded: false), reportPaths));
        Assert.False(IsOtherFolderCopy(Link(@"C:\old\KR.rvt", loaded: false), reportPaths));
        Assert.False(IsOtherFolderCopy(Link(@"C:\old\VK.rvt", loaded: false), reportPaths));
        Assert.False(IsOtherFolderCopy(Link(@"C:\k2\AR.rvt", loaded: false), [@"C:\k1\AR.rvt", @"C:\k2\AR.rvt"]));
    }

    [Fact]
    public void APathThatIsNotOnADiskStillMatchesByName()
    {
        LinkEntry[] links = [Link(@"C:\b\AR.rvt", loaded: true)];

        Assert.Equal((Decision.Loaded, 0), Decide(links, "BIM 360://project/AR.rvt", "AR", Missing));
    }

    [Fact]
    public void ExactPathWinsOverALoadedLinkWithTheSameName()
    {
        LinkEntry[] links =
        [
            Link(ReportPath, loaded: false),
            Link(@"\\server\proj\AR.rvt", loaded: true),
        ];

        Assert.Equal((Decision.NeedsLoad, 0), Decide(links, ReportPath, "AR", Exists));
    }

    [Fact]
    public void NestedLinksAreReusedAndTopLevelLinksTakePrecedence()
    {
        LinkEntry nestedLoaded = new(null, "AR", true) { TypeName = "AR.rvt", IsNested = true };
        LinkEntry topLoaded = Link(@"C:\b\AR.rvt", loaded: true);
        Assert.Equal((Decision.Loaded, 0), Decide([nestedLoaded], null, "AR", Missing));
        Assert.Equal((Decision.Loaded, 1), Decide([nestedLoaded, topLoaded], null, "AR", Missing));

        LinkEntry nestedUnloaded = new(null, "AR", false) { TypeName = "AR.rvt", IsNested = true };
        LinkEntry topUnloaded = Link(@"C:\b\AR.rvt", loaded: false);
        Assert.Equal((Decision.NeedsLoad, 0), Decide([nestedUnloaded], null, "AR", Missing));
        Assert.Equal((Decision.NeedsLoad, 1), Decide([nestedUnloaded, topUnloaded], null, "AR", Exists));
    }

    [Fact]
    public void MatchesLinksByTypeNameDocumentPathAndCentralPath()
    {
        LinkEntry cloudNamed = new("BIM 360://guid-123/model.rvt", "model.rvt", true) { TypeName = "AR.rvt" };
        Assert.Equal((Decision.Loaded, 0), Decide([cloudNamed], null, "AR", Missing));

        LinkEntry byCentral = new(null, "LocalCopy", false) { CentralPath = @"\\server\proj\AR.rvt", DocumentPath = @"C:\local\AR_user.rvt" };
        Assert.Equal((Decision.NeedsLoad, 0), Decide([byCentral], @"\\server\proj\AR.rvt", "AR", Missing));
    }

    [Fact]
    public void HasMatchingLinkDetectsAnyExistingLinkRegardlessOfLoadOrNestingState()
    {
        LinkEntry[] links =
        [
            new(@"\\server\proj\AR.rvt", "AR", false) { TypeName = "AR_Link.rvt", IsNested = true },
            new("BIM 360://guid/file.rvt", "file", true) { CentralPath = @"\\server\proj\KR.rvt" },
        ];

        // A nested link counts only by its path: it belongs to its parent, so it must not block adding the file.
        Assert.True(HasMatchingLink(links, @"\\server\proj\AR.rvt"));
        Assert.False(HasMatchingLink(links, @"Z:\other\AR.rvt"));
        Assert.False(HasMatchingLink(links, null, "AR_Link"));
        Assert.True(HasMatchingLink(links, @"\\server\proj\KR.rvt"));
        Assert.True(HasMatchingLink(links, null, "KR"));
        Assert.False(HasMatchingLink(links, @"Z:\proj\OV.rvt", "OV"));
        Assert.False(HasMatchingLink(links, " ", null));
    }

    [Fact]
    public void UnloadableEntryFallsBackToLoadableNameOrNestedManageLinksEntry()
    {
        LinkEntry[] brokenPathWithValidName =
        [
            Link(ReportPath, loaded: false),
            Link(@"\\server\proj\AR.rvt", loaded: false),
        ];
        Assert.Equal((Decision.NeedsLoad, 1), Decide(brokenPathWithValidName, null, "AR", path => !SamePath(path, ReportPath)));
        Assert.Equal((Decision.FileNotFound, 0), Decide(brokenPathWithValidName, ReportPath, "AR", path => !SamePath(path, ReportPath)));

        LinkEntry[] brokenTopWithNested =
        [
            Link(@"C:\missing\AR.rvt", loaded: false),
            new(null, "AR", false) { TypeName = "AR.rvt", IsNested = true },
        ];
        Assert.Equal((Decision.NeedsLoad, 1), Decide(brokenTopWithNested, null, "AR", Missing));
    }

    [Fact]
    public void EmptyModelStemsNeverMatchEachOther()
    {
        LinkEntry[] links = [Link(@"C:\dir\", loaded: true), Link(".rvt", loaded: false)];
        Assert.Equal((Decision.NotInProject, -1), Decide(links, @"Z:\other\.rvt", ".rvt", Exists));
        Assert.False(HasMatchingLink(links, @"C:\other\", ".rvt"));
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
    [InlineData("C:/a/AR.rvt", true)]
    [InlineData(@"\\server\a\AR.rvt", true)]
    [InlineData("//server/a/AR.rvt", true)]
    [InlineData("C:AR.rvt", false)]
    [InlineData(@"\01_PROJECT\AR.rvt", false)]
    [InlineData(@"\\", false)]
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
    [InlineData(".rvt", "")]
    public void ModelNameDropsFolderAndRvtExtensionOnly(string input, string expected) =>
        Assert.Equal(expected, GetModelName(input));

    [Theory]
    [InlineData(@"Z:\proj\AR_отсоединено.rvt", true)]
    [InlineData("AR_ОТСОЕДИНЕНО", true)]
    [InlineData("AR отсоединено.rvt", true)]
    [InlineData(@"Z:\отсоединено\AR.rvt", false)]
    [InlineData("AR_отсоединено_v2.rvt", false)]
    public void DetachedCopyIsRecognizedByModelNameEnding(string input, bool expected) =>
        Assert.Equal(expected, IsDetachedCopy(input));

    [Fact]
    public void SelectLinksToUnloadKeepsRequiredAndUnloadedLinksAndUnloadsRest()
    {
        LinkEntry[] links =
        [
            new(@"Z:\proj\AR.rvt", "AR", true),
            new(@"Z:\proj\KR.rvt", "KR", true),
            new("BIM 360://guid/model.rvt", "model.rvt", true) { TypeName = "OV.rvt" },
            new(null, "LocalCopy", true) { DocumentPath = @"C:\local\VK_user.rvt", CentralPath = @"\\server\proj\VK.rvt" },
            new(@"Z:\proj\EL.rvt", "EL", false),
            new(@"Z:\proj\TX.rvt", "TX", true),
        ];

        int[] unload = SelectLinksToUnload(links,
        [
            (@"z:/PROJ/ar.rvt", "AR"),
            (null, "OV"),
            (@"\\server\proj\VK.rvt", null),
        ]);

        Assert.Equal([1, 5], unload);
    }

    [Fact]
    public void SelectLinksToUnloadUnloadsAllLoadedTopLevelLinksWhenNoLinksAreRequired()
    {
        LinkEntry[] links =
        [
            Link(@"Z:\proj\AR.rvt", loaded: true),
            Link(@"Z:\proj\KR.rvt", loaded: false),
            new(null, "Nested", true) { IsNested = true },
        ];

        Assert.Equal([0], SelectLinksToUnload(links, []));
    }

    [Fact]
    public void SelectLinksToUnloadKeepsTopLevelRootWhenNestedLinkIsRequired()
    {
        LinkEntry[] links =
        [
            new(@"Z:\proj\HostAR.rvt", "HostAR", true),
            new(null, "NestedEL", true) { TypeName = "NestedEL.rvt", IsNested = true },
            new(@"Z:\proj\Unused.rvt", "Unused", true),
            new(null, "NestedUnused", true) { TypeName = "NestedUnused.rvt", IsNested = true },
        ];

        int FindRoot(int index) => index switch
        {
            1 => 0,
            3 => 2,
            _ => -1,
        };

        Assert.Equal([2], SelectLinksToUnload(links, [(null, "NestedEL")], FindRoot));
        Assert.Equal([0, 2], SelectLinksToUnload(links, [], FindRoot));
    }

    [Fact]
    public void SelectLinksToUnloadIgnoresUnidentifiedRequiredTargets()
    {
        LinkEntry[] links =
        [
            Link(@"Z:\proj\AR.rvt", loaded: true),
        ];

        Assert.Equal([0], SelectLinksToUnload(links, [(null, " "), ("", null)]));
    }

    [Theory]
    [InlineData("3343_01_01_S2_KJ01_01_M3_y", new[] { 0, 1 })]
    [InlineData("3343_01_01_s2_KJ01_01_M3", new[] { 0, 1 })]
    [InlineData("3343_02_01_P_KJ01_01_M3", new[] { 6 })]
    [InlineData("3343_02_01_P1_KJ01_01_M3", new[] { 7 })]
    // Without a section in the name of the model no link can be ruled out.
    [InlineData("Tower_KJ01", new[] { 0, 1, 2, 3, 4, 6, 7 })]
    public void SectionLinksShareTheStartOfTheModelName(string modelName, int[] expected)
    {
        LinkEntry[] links =
        [
            new(@"B:\VK\3343_01_01_S2_VK01_01_M3.rvt", "VK", false) { TypeName = "3343_01_01_S2_VK01_01_M3.rvt" },
            new(null, "3343_01_01_S2_OV01_01_M3", true),
            new(null, "3343_01_01_S1_OV01_01_M3", true),
            new(null, "3343_01_01_S21_OV01_01_M3", true),
            new(null, "3343_02_01_S2_AR01_01_M3", true),
            new(null, "3343_01_01_S2_EL01_01_M3", true) { IsNested = true },
            new(null, "3343_02_01_P_VK01_01_M3", true),
            new(null, "3343_02_01_P1_VK01_01_M3", true),
        ];

        Assert.Equal(expected.Select(index => links[index]), SelectSectionLinks(links, modelName));
    }
}
