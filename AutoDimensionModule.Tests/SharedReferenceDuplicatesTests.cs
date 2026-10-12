using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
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

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    public void FullyDuplicatedRequiresNonemptyAndEntireFaceSet(int duplicateCount, int faceCount, bool expected)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            DuplicateFaces = duplicateCount,
            ReferenceFaceCount = faceCount,
        };

        Assert.Equal(expected, line.AllFacesDuplicated);
    }

    [Fact]
    public void AllFacesCanBeCoveredByDifferentPartners()
    {
        long[][] ids = [[1, 2], [1], [2]];
        string[][] faces = [["a", "a", "b"], ["a"], ["b"]];
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(ids, faces);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            DuplicateFaces = counts[0],
            ReferenceFaceCount = faces[0].Distinct().Count(),
        };

        Assert.True(line.AllFacesDuplicated);
        Assert.Equal([1, 2], partners[0].OrderBy(static index => index));
    }
}
