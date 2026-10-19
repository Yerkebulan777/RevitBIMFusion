using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SharedFacesScoreTests
{
    [Theory]
    [InlineData(4, 4, 2, "0.5")]
    [InlineData(4, 6, 2, "0.5")]
    [InlineData(2, 6, 2, "1")]
    [InlineData(6, 2, 2, "1")]
    [InlineData(4, 4, 4, "1")]
    [InlineData(4, 4, 0, "0")]
    [InlineData(0, 4, 0, "0")]
    [InlineData(4, 0, 0, "0")]
    [InlineData(0, 0, 0, "0")]
    public void MergeScoresSharedFractionOfSmallerFaceSet(int leftCount, int rightCount, int shared, string expected)
    {
        using var pairMin = new PairMinScoreScope();
        FaceKey[] left = [.. Enumerable.Range(1, leftCount).Select(id => new FaceKey(id, 0, 0, 0))];
        FaceKey[] right = [.. left.Take(shared), .. Enumerable.Range(100, rightCount - shared).Select(id => new FaceKey(id, 0, 0, 0))];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());
        DimLineJournal.Lines.Clear();

        List<DimLine> merged = RoomLineMerger.Merge([Line(1, left), Line(2, right)], context);

        Assert.Single(merged);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains(" faces=" + expected + " ") && text.Contains(" + WallBetween=1 + Unique="));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0.5, 0, 0.5)]
    [InlineData(0.25, 0.8, 0.8)]
    [InlineData(1, 0.5, 1)]
    public void CommonIsTheStrongerOfFacesAndSupportsInAnyOrder(double faces, double supports, double expected)
    {
        Assert.Equal(expected, DimPairScore.CommonShare(faces, supports));
        Assert.Equal(expected, DimPairScore.CommonShare(supports, faces));
    }

    [Fact]
    public void SharedBonusCountsInPairMinimum()
    {
        var line = new DimLineScore(1, 1, 1, double.PositiveInfinity);
        var below = new DimPairScore(3, 0, 0);
        DimPairScore enough = below with { Common = 0.5 };

        Assert.StartsWith("pair-score", RoomLineMerger.ScoreMiss(line with { Length = 2.5 }, below, 0));
        Assert.Equal(3.5, enough.Total);
        Assert.Null(RoomLineMerger.ScoreMiss(line with { Length = 2.5 }, enough, 0));
    }

    [Fact]
    public void SharingRequiresSameHostAndFaceCenter()
    {
        FaceKey[] left = [new(1, 2, 3, 4)];
        Assert.Equal(1, DimPairScore.SharedFacesShare(left, [new(1, 2, 3, 4)]));
        Assert.Equal(0, DimPairScore.SharedFacesShare(left, [new(2, 2, 3, 4)]));
        Assert.Equal(0, DimPairScore.SharedFacesShare(left, [new(1, 5, 3, 4)]));
    }

    private static DimLine Line(int id, IReadOnlyList<FaceKey> faces)
        => new(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(2000), 0, [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
            ReferenceFaces = faces,
        };
}
