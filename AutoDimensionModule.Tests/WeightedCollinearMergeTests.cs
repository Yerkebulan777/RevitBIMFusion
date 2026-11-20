using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class WeightedCollinearMergeTests : IDisposable
{
    private readonly double _savedLine = DimensionThresholds.MergeLineMinScore;
    private readonly double _savedPair = DimensionThresholds.MergePairMinScore;
    private readonly double _savedMergeMaxPerp = DimensionThresholds.MergeMaxPerpMm;
    private readonly double _savedCommonEndTouch = DimensionThresholds.CommonEndTouchMm;

    public WeightedCollinearMergeTests()
    {
        DimensionThresholds.MergeLineMinScore = -10;
        DimensionThresholds.MergePairMinScore = -10;
        // Границы порогов проверяются без бонуса касания торцов: fixture-линии стыкуются концами, +1 к Common сдвинул бы границы.
        DimensionThresholds.CommonEndTouchMm = -1;
    }

    public void Dispose()
    {
        DimensionThresholds.MergeLineMinScore = _savedLine;
        DimensionThresholds.MergePairMinScore = _savedPair;
        DimensionThresholds.MergeMaxPerpMm = _savedMergeMaxPerp;
        DimensionThresholds.CommonEndTouchMm = _savedCommonEndTouch;
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 1500, 1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 1501, 1, 2)]
    [InlineData((int)BoundaryWeight.Insulation, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Insulation, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 1500, 1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 1501, 1, 2)]
    [InlineData((int)BoundaryWeight.RoomHole, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 1500, 1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 1501, 1, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 1501, -1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1500, 1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1501, 1, 2)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1500, -1, 1)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1501, -1, 2)]
    public void CommonLimitAppliesToBothNormalsRegardlessOfWeight(int weightValue, double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, (BoundaryWeight)weightValue), Line(2, (BoundaryWeight)weightValue, offsetMm, normal)).Count);

    [Theory]
    [InlineData(1501, 1, 1)]
    [InlineData(3000, 1, 1)]
    [InlineData(3001, 1, 2)]
    [InlineData(1501, -1, 1)]
    [InlineData(3000, -1, 1)]
    [InlineData(3001, -1, 2)]
    public void SharedRoomDoublesUnifiedMergeLimit(double offsetMm, int normal, int count)
    {
        RoomRef room = new(new ElementId(101), 100);
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [room] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [room] }).Count);
    }

    [Theory]
    [InlineData(1500, 1)]
    [InlineData(1501, 2)]
    public void MixedWeightUsesUnifiedCommonLimit(double offsetMm, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Brickwork, offsetMm)).Count);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void ZeroCommonLimitOnlyMergesOnSameAxis(double offsetMm, int count)
    {
        DimensionThresholds.MergeMaxPerpMm = 0;
        Assert.Equal(count, Merge(Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)).Count);
    }

    [Theory]
    [InlineData(1500, 1, 1)]
    [InlineData(1501, 1, 2)]
    [InlineData(1500, -1, 1)]
    [InlineData(1501, -1, 2)]
    public void LinesWithoutRoomsUseSameUnifiedLimit(double offsetMm, int normal, int count)
        => Assert.Equal(count, Merge(Line(1, BoundaryWeight.Brickwork) with { Rooms = [] }, Line(2, BoundaryWeight.Brickwork, offsetMm, normal) with { Rooms = [] }).Count);

    [Theory]
    [InlineData(30, 2)]
    [InlineData(31, 2)]
    [InlineData(40, 2)]
    public void FiftyMmWallExceptionDoesNotSkipScoreMinimum(double offsetMm, int count)
    {
        DimensionThresholds.MergeMaxPerpMm = 60;
        DimensionThresholds.MergeLineMinScore = 100;
        PlanWallAxes.Axis wall = new(new XYZ(0, UnitManager.MmToFoot(90), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, 99);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds());
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms([Line(1, BoundaryWeight.Insulation), Line(2, BoundaryWeight.Insulation, offsetMm)], context).Count);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, 1, 1.0)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, -1, -1.0)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Brickwork, 1, 0.0)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Brickwork, -1, 0.0)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Insulation, -1, 0.0)]
    public void MixedWeightPairGetsZeroShiftScoreRegardlessOfNormalDirection(int leftWeight, int rightWeight, int secondNormal, double expectedShift)
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(1, (BoundaryWeight)leftWeight);
        DimLine second = Line(2, (BoundaryWeight)rightWeight, normal: secondNormal);

        Assert.Single(Merge(first, second));
        Assert.Equal(expectedShift, MergePairFactors.Of(first, second).Shift, 2);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, 1, 3.0, 1)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Brickwork, 1, 4.0, 2)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, -1, 3.0, 2)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Brickwork, -1, 2.0, 1)]
    public void MixedWeightZeroShiftAffectsPairScoreThreshold(int leftWeight, int rightWeight, int secondNormal, double pairMinScore, int expectedCount)
    {
        DimensionThresholds.MergePairMinScore = pairMinScore;
        DimLineJournal.Lines.Clear();
        DimLine first = Line(1, (BoundaryWeight)leftWeight);
        DimLine second = Line(2, (BoundaryWeight)rightWeight, normal: secondNormal);

        Assert.Equal(expectedCount, Merge(first, second).Count);
        if (expectedCount == 2 && leftWeight != rightWeight)
        {
            Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" + Shift=0 + ") && text.Contains("weights=Insulation/Brickwork"));
        }
    }

    [Fact]
    public void GeoTouchBonusPushesBoundaryPairOverTheThreshold()
    {
        DimLine first = Line(1, BoundaryWeight.Insulation);
        DimLine second = Line(2, BoundaryWeight.Brickwork, normal: 1);
        DimLineJournal.Lines.Clear();
        DimensionThresholds.MergePairMinScore = 4;
        Assert.Equal(2, Merge(first, second).Count); // Бонус выключен (ctor): пара 3.5 < 4, линии остаются.

        double savedTouch = DimensionThresholds.CommonEndTouchMm;
        try
        {
            DimensionThresholds.CommonEndTouchMm = 50;
            DimLineJournal.Lines.Clear();
            Assert.Single(Merge(first, second)); // Торцы совпадают: касание даёт Common +1, пара 4.5 ≥ 4 — склейка.
        }
        finally
        {
            DimensionThresholds.CommonEndTouchMm = savedTouch;
        }
    }

    private static List<DimLine> Merge(DimLine first, DimLine second)
        => RoomLineMerger.MergeAcrossRooms([first, second], new(new View(), new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) }, [], [], new TraceIds()));

    private static DimLine Line(int id, BoundaryWeight weight, double offsetMm = 0, int normal = 1) => new(new XYZ(1, 0, 0), new XYZ(0, normal, 0), UnitManager.MmToFoot((id - 1) * 1000), UnitManager.MmToFoot(id * 1000), UnitManager.MmToFoot(offsetMm * normal), [])
    {
        Rooms = [new(new ElementId(100 + id), 100)],
        TraceId = id,
        Weight = weight,
        OwnBoundaryElementIds = [new ElementId(id)],
        ElementWeights = new Dictionary<long, BoundaryWeightVote> { [id] = new(weight, "вес") },
    };
}
