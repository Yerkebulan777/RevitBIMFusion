using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SharedReferenceDuplicatesTests
{
    [Fact]
    public void SharedFaceOnSharedElementCountsOnBothLines()
    {
        int[] counts = SharedReferenceDuplicates.Count(
            [[1, 2], [2]],
            [["face-a", "face-b"], ["face-b", "face-c"]]);

        Assert.Equal([1, 1], counts);
    }

    [Fact]
    public void SameFaceWithoutSharedElementIsNotADuplicate()
    {
        int[] counts = SharedReferenceDuplicates.Count(
            [[1], [2]],
            [["face-a"], ["face-a"]]);

        Assert.Equal([0, 0], counts);
    }

    [Fact]
    public void EachSharedFaceCountsOnce()
    {
        int[] counts = SharedReferenceDuplicates.Count(
            [[7], [7]],
            [["a", "a", "b"], ["a", "b"]]);

        Assert.Equal([2, 2], counts);
    }

    [Fact]
    public void ThirdLineWithoutTheSharedElementStaysClear()
    {
        int[] counts = SharedReferenceDuplicates.Count(
            [[1], [1], [9]],
            [["face"], ["face"], ["face"]]);

        Assert.Equal([1, 1, 0], counts);
    }
}
