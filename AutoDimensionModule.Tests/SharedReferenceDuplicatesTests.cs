using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SharedReferenceDuplicatesTests
{
    [Fact]
    public void SharedFaceOnSharedElementCountsOnBothLines()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1, 2], [2]],
            [["face-a", "face-b"], ["face-b", "face-c"]]);

        Assert.Equal([1, 1], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
    }

    [Fact]
    public void SameFaceWithoutSharedElementIsNotADuplicate()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1], [2]],
            [["face-a"], ["face-a"]]);

        Assert.Equal([0, 0], counts);
        Assert.Empty(partners[0]);
        Assert.Empty(partners[1]);
    }

    [Fact]
    public void EachSharedFaceCountsOnce()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[7], [7]],
            [["a", "a", "b"], ["a", "b"]]);

        Assert.Equal([2, 2], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
    }

    [Fact]
    public void ThirdLineWithoutTheSharedElementStaysClear()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1], [1], [9]],
            [["face"], ["face"], ["face"]]);

        Assert.Equal([1, 1, 0], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
        Assert.Empty(partners[2]);
    }
}
