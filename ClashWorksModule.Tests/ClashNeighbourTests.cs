using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashNeighbourTests
{
    private static bool IsLinked(ClashElement item) => item.SourceModel == "AR";

    [Theory]
    [InlineData(1, 10, 110, true)]
    [InlineData(-1, 110, 100, true)]
    [InlineData(1, 110, 100, false)]
    [InlineData(1, 10, 110.01, false)]
    public void ParallelPipesNeedOverlappingSpansAndCloseSurfaces(double cosine, double start, double offset, bool expected)
    {
        double distanceSquared = start * start + offset * offset;
        var axes = new PipeContact.Axes(100, 80, cosine, start, cosine * start, distanceSquared);
        bool contact = PipeContact.SidesTouch(axes, 100, PipeContact.NeighbourToleranceMm);

        Assert.Equal(expected, contact);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(110, true)]
    [InlineData(110.01, false)]
    [InlineData(500, false)]
    public void CrossedPipesUseSurfaceGapAtMidSpan(double offset, bool expected)
    {
        double distanceSquared = 50 * 50 + 40 * 40 + offset * offset;
        var axes = new PipeContact.Axes(100, 80, 0, 50, -40, distanceSquared);
        bool contact = PipeContact.SidesTouch(axes, 100, PipeContact.NeighbourToleranceMm);

        Assert.Equal(expected, contact);
    }

    [Fact]
    public void ContactBeyondTheEndOfThePipeDoesNotCount()
    {
        var axes = new PipeContact.Axes(10, 80, 0, 50, -40, 14100);
        bool contact = PipeContact.SidesTouch(axes, 100, PipeContact.NeighbourToleranceMm);

        Assert.False(contact);
    }

    [Fact]
    public void ReversedAndRepeatedResolvedRowsExcludeOneLocalElement()
    {
        ClashIssue first = Row("1", 10, 99);
        ClashIssue row = Row("2", 11, 99, ClashStatus.Resolved);
        ClashIssue reversed = row with { FirstElement = row.SecondElement, SecondElement = row.FirstElement };

        long[] excluded = first.ResolvedNeighbourIds([first, reversed, reversed], IsLinked);

        Assert.Equal([11L], excluded);
    }

    [Fact]
    public void OtherModelsAndOtherLinksDoNotExcludeNeighbours()
    {
        ClashIssue first = Row("1", 10, 99);
        ClashIssue differentLink = Row("2", 11, 98, ClashStatus.Resolved);
        ClashIssue differentModel = differentLink with { SecondElement = new ClashElement(99, "KR") };

        long[] excluded = first.ResolvedNeighbourIds([first, differentModel, differentLink], IsLinked);

        Assert.Empty(excluded);
    }

    [Fact]
    public void ALocalPairDoesNotExcludeNeighbours()
    {
        ClashIssue first = Row("1", 10, 99) with { SecondElement = new ClashElement(99, "VK") };
        ClashIssue other = Row("2", 11, 99, ClashStatus.Resolved) with { SecondElement = first.SecondElement };

        long[] excluded = first.ResolvedNeighbourIds([first, other], IsLinked);

        Assert.Empty(excluded);
    }

    [Fact]
    public void OnlyExclusivelyResolvedNeighboursOfThisLinkAreExcluded()
    {
        ClashIssue first = Row("1", 10, 99);
        ClashIssue[] rows =
        [
            first, Row("2", 11, 99, ClashStatus.Resolved), Row("3", 12, 99, ClashStatus.Resolved),
            Row("4", 12, 99), Row("5", 13, 98, ClashStatus.Resolved),
        ];

        long[] excluded = first.ResolvedNeighbourIds(rows, IsLinked);

        Assert.Equal([11L], excluded);
    }

    [Fact]
    public void LinkPathSpellingDoesNotHideAnUnresolvedNeighbour()
    {
        var link = new ClashElement(99, "AR", @"Z:\Project\AR.rvt");
        ClashIssue first = Row("1", 10, 99) with { SecondElement = link };
        ClashIssue resolved = Row("2", 11, 99, ClashStatus.Resolved) with
        {
            SecondElement = new ClashElement(99, "AR", @"z:/project/ar.RVT"),
        };
        ClashIssue open = Row("3", 11, 99) with { SecondElement = link };
        ClashIssue differentModel = Row("4", 12, 99, ClashStatus.Resolved) with
        {
            SecondElement = new ClashElement(99, "AR", @"Z:\Other\AR.rvt"),
        };

        Assert.Equal([11L], first.ResolvedNeighbourIds([first, resolved, differentModel], IsLinked));
        Assert.Empty(first.ResolvedNeighbourIds([first, resolved, open, differentModel], IsLinked));
    }

    private static ClashIssue Row(string name, long local, long linked, ClashStatus status = ClashStatus.New) =>
        new(name, "", status, "", new ClashElement(local, "VK"), new ClashElement(linked, "AR"), null, RowFingerprint: name);
}
