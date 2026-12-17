using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashNeighbourTests
{
    private static bool IsLinked(ClashElement item) => item.SourceModel == "AR";

    [Fact]
    public void RowsOnTheSameLinkedWallGiveTheirOtherElements()
    {
        ClashIssue first = Row("1", local: 10, linked: 99);
        ClashIssue second = Row("2", local: 11, linked: 99);
        ClashIssue third = Row("3", local: 12, linked: 98);

        ClashElement[] neighbours = first.FindNeighbourElements([first, second, third], IsLinked);

        Assert.Equal([new ClashElement(11, "VK")], neighbours);
    }

    [Fact]
    public void NoSharedElementMeansNoNeighbours() =>
        Assert.Empty(Row("1", 10, 99).FindNeighbourElements([Row("2", 11, 98)], IsLinked));

    [Fact]
    public void ASharedLocalElementIsNotANeighbourLink()
    {
        ClashIssue first = Row("1", local: 10, linked: 99);
        ClashIssue second = Row("2", local: 10, linked: 98);

        Assert.Empty(first.FindNeighbourElements([first, second], IsLinked));
    }

    [Fact]
    public void TheSameIdInAnotherModelIsAnotherElement()
    {
        ClashIssue first = Row("1", local: 10, linked: 99);
        var other = new ClashIssue("2", "", ClashStatus.New, "", new ClashElement(11, "VK"), new ClashElement(99, "KR"), null, RowFingerprint: "2");

        Assert.Empty(first.FindNeighbourElements([first, other], IsLinked));
    }

    [Fact]
    public void AResolvedRowIsNotANeighbour()
    {
        ClashIssue first = Row("1", local: 10, linked: 99);
        ClashIssue resolved = Row("2", local: 11, linked: 99, ClashStatus.Resolved);

        Assert.Empty(first.FindNeighbourElements([first, resolved], IsLinked));
    }

    [Fact]
    public void ARepeatedNeighbourIsListedOnce()
    {
        ClashIssue first = Row("1", local: 10, linked: 99);

        Assert.Single(first.FindNeighbourElements([first, Row("2", 11, 99), Row("3", 11, 99)], IsLinked));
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

        Assert.Equal([11L], first.ResolvedNeighbourIds(rows, IsLinked));
    }

    private static ClashIssue Row(string name, long local, long linked, ClashStatus status = ClashStatus.New) =>
        new(name, "", status, "", new ClashElement(local, "VK"), new ClashElement(linked, "AR"), null, RowFingerprint: name);
}
