using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SharedFacesScoreTests : IDisposable
{
    private readonly double _savedCommonEndTouch = DimensionThresholds.CommonEndTouchMm;

    // Факты geo считают от боевого допуска касания (50 мм).
    public SharedFacesScoreTests() => DimensionThresholds.CommonEndTouchMm = 50;

    public void Dispose() => DimensionThresholds.CommonEndTouchMm = _savedCommonEndTouch;

    [Theory]
    [InlineData(4, 4, 2, "0")]
    [InlineData(4, 6, 2, "0")]
    [InlineData(2, 6, 2, "1")]
    [InlineData(6, 2, 2, "1")]
    [InlineData(4, 4, 4, "1")]
    [InlineData(4, 4, 0, "-1")]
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

        DimLine first = Line(1, left);
        DimLine second = Line(2, right);

        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([first, second], context);

        Assert.Single(merged);
        string factors = MergePairFactors.Of(first, second).FormatFactors();
        Assert.Contains(" faces=" + expected + " ", factors);
        Assert.Contains(" + WallBetween=1 + Duplicates=", factors);
    }

    [Theory]
    [InlineData(0, 0, false, 0)]
    [InlineData(-1, -1, false, -1)]
    [InlineData(0.5, 0, false, 0.5)]
    [InlineData(0.25, 0.8, false, 0.8)]
    [InlineData(1, 0.5, false, 1)]
    [InlineData(-1, -1, true, 1)]
    [InlineData(-0.5, 0.8, true, 1)]
    public void CommonIsTheStrongerOfFacesSupportsAndGeoTouch(double faces, double supports, bool endsTouch, double expected)
    {
        Assert.Equal(expected, DimPairScore.CommonShare(faces, supports, endsTouch ? 1 : -1));
        Assert.Equal(expected, DimPairScore.CommonShare(supports, faces, endsTouch ? 1 : -1));
    }

    [Theory]
    [InlineData(30, 0, 1, "30mm")]    // стык в пределах допуска
    [InlineData(50, 0, 1, "50mm")]    // ровно порог берётся
    [InlineData(30, 145, 1, "30mm")]  // вдоль-осевой зазор, как в DimStep.Dimensions: перпендикуляр оценивает Collinearity
    [InlineData(300, 0, 0, "300mm")]  // нет общих граней (0) и опор (−1), касания нет → нейтральный 0
    public void EndGapDrivesGeoTouch(double gapMm, double offsetMm, double expectedCommon, string expectedGeo)
    {
        DimLine first = Line(1, fromMm: 0, toMm: 2000);
        DimLine second = Line(2, fromMm: 2000 + gapMm, toMm: 4000, offsetMm: offsetMm);
        DimPairScore pair = MergePairFactors.Of(first, second);
        Assert.Equal(expectedCommon, pair.Common);
        Assert.Contains(" geo=" + expectedGeo, pair.CommonDetails);
    }

    [Fact]
    public void EndGapAndCommonAgreeInBothOrdersForEqualLengthNearlyParallelLines()
    {
        const double angle = Math.PI / 3600; // 0.05°
        const double secondStart = 8.1650390625;
        DimLine first = Line(1) with { AlongMax = 8 };
        DimLine second = Line(2, offsetMm: 1000) with
        {
            Direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0),
            ShiftNormal = new XYZ(-Math.Sin(angle), Math.Cos(angle), 0),
            AlongMin = secondStart,
            AlongMax = secondStart + 8,
        };

        Assert.Equal(first.Length, second.Length);
        MergeFrame forward = MergeFrame.Create(first, second);
        MergeFrame reverse = MergeFrame.Create(second, first);
        Assert.Equal(forward.EndsGapMm(), reverse.EndsGapMm());
        Assert.True(forward.AreEndsMetMm(50));
        Assert.True(reverse.AreEndsMetMm(50));
        Assert.Equal(1, MergePairFactors.Of(first, second).Common);
        Assert.Equal(1, MergePairFactors.Of(second, first).Common);
    }

    [Fact]
    public void SharingRequiresSameHostAndFaceCenter()
    {
        FaceKey[] left = [new(1, 2, 3, 4)];
        Assert.Equal(1, DimPairScore.SharedFacesShare(left, [new(1, 2, 3, 4)]));
        Assert.Equal(-1, DimPairScore.SharedFacesShare(left, [new(2, 2, 3, 4)]));
        Assert.Equal(-1, DimPairScore.SharedFacesShare(left, [new(1, 5, 3, 4)]));
    }

    private static DimLine Line(int id, IReadOnlyList<FaceKey>? faces = null, double fromMm = 0, double toMm = 2000, double offsetMm = 0)
        => new(XYZ.BasisX, XYZ.BasisY, UnitManager.MmToFoot(fromMm), UnitManager.MmToFoot(toMm), UnitManager.MmToFoot(offsetMm), [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
            ReferenceFaces = faces ?? [],
        };
}
