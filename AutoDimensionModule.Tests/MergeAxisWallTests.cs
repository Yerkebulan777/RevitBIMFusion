using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeAxisWallTests
{
    [Theory]
    [InlineData(2000, 4000, 0, -1)]
    [InlineData(2000, 4000, 500, -1)]
    [InlineData(2000, 4000, 1000, -1)]
    [InlineData(4000, 2000, 0, 1)]
    [InlineData(0, 2000, 500, 1)]
    [InlineData(2000, 0, 500, -1)]
    [InlineData(0, 0, 500, 1)]
    [InlineData(2000, 2000, 500, 1)]
    [InlineData(1000, 2000, 500, -1)]
    [InlineData(1000, 0, 500, -1)]
    [InlineData(1000, 500, 500, 1)]
    public void BothNormalsAreScoredAtEveryPosition(int front, int back, int target, int expectedSign)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        List<PlanWallAxes.Axis> walls = [];
        if (front > 0)
        {
            walls.Add(Wall(target + front, 100));
        }
        if (back > 0)
        {
            walls.Add(Wall(target - back, 101));
        }

        DimLine first = Line(1, target, length: 9000);
        DimLine second = Line(2, -target, -1, length: 9000) with { AlongMin = Mm(9000), AlongMax = Mm(18000) };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds()) { BuildingCenter = new XYZ(0, Mm(10000), 0) }));
        Assert.Equal(expectedSign, merged.ShiftNormal.Y, 9);
    }

    [Theory]
    [InlineData(-1000, 500)] // A column 1500 mm from the midpoint axis does not matter.
    [InlineData(200, 500)] // Exactly 300 mm from the midpoint axis is allowed.
    [InlineData(201, 1000)] // 299 mm: the midpoint axis is rejected, the parent axis 1000 mm (500 mm from the column) takes the merge.
    [InlineData(500, 1000)] // The column centre on the midpoint axis.
    public void ColumnCentreKeepsMergedAxisAtLeast300MmAway(int columnYMm, int expectedMm)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds())
        {
            ColumnCenters = [new ColumnCenter(7, new XYZ(Mm(1000), Mm(columnYMm), 0))],
        };

        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));

        Assert.Equal(expectedMm, Position(merged));
    }

    // Column centre at 1000 mm, both parents 1000 mm from it. Shift normal +Y: the centre is ahead of an axis below it (500 mm) and behind an axis above it (250 mm).
    [Theory]
    [InlineData(501, 1, true)]
    [InlineData(500, 1, false)]
    [InlineData(1249, 1, true)]
    [InlineData(1250, 1, false)]
    [InlineData(1250, -1, true)] // The merged line shifts the other way: the centre is ahead, 250 < 500.
    public void ColumnCentreAheadKeepsFiveHundredAndBehindKeepsTwoHundredFifty(int axisPerpMm, int normalSign, bool rejected)
    {
        using var scope = new PairMinScoreScope(wallAhead: 500, wallBehind: 250);
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 0) with { AlongMin = Mm(900), AlongMax = Mm(1800) });
        IReadOnlyList<ColumnCenter> columns = [new ColumnCenter(7, new XYZ(Mm(900), Mm(1000), 0))];

        string? reason = RoomMergePair.GetColumnRejectionReason(pair, pair.CreateSpanAtOffset(Mm(axisPerpMm)), columns, normalSign);

        Assert.Equal(rejected, reason is not null);
    }

    [Theory]
    [InlineData(-1500, 1)] // The parent axis at 0 is still within the own-wall maximum, so the pair merges.
    [InlineData(-1501, 2)] // Every axis (0, midpoint, 1000) is beyond it.
    public void RejectsAxisBeyondOwnWallMaximum(int ownWall, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Position(line) == 0 ? denseFaces : [],
        };
        DimLine first = Line(1, 0);
        DimLine second = Line(2, 1000) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], Context(references, own: [Wall(ownWall, 1)]));
        Assert.Equal(expectedCount, result.Count);
        if (expectedCount == 1)
        {
            Assert.Equal(0, Position(result[0]));
        }
    }

    [Theory]
    [InlineData(-1500, 1)] // The parent axis at 0 is still within the own-wall maximum, so the pair merges.
    [InlineData(-1501, 2)] // Every axis (0, midpoint, 1000) is beyond it.
    public void OpposingNormalsUseUniformOwnWallMaximum(int ownWall, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(Mm(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y) == 0 ? denseFaces : [],
        };
        DimLine first = Line(1, 0);
        DimLine second = Line(2, -1000, -1) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        var context = new DimLineContext(new View(), references, [Wall(ownWall, 1)], [], new TraceIds()) { BuildingCenter = new XYZ(0, Mm(10000), 0) };
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], context);
        Assert.Equal(expectedCount, result.Count);
        if (expectedCount == 1)
        {
            Assert.Equal(0, UnitManager.FootToWholeMm(result[0].PerpOffset * result[0].ShiftNormal.Y));
        }
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(50, 2)]
    [InlineData(51, 2)]
    public void OwnWallRuleAppliesAtAnyPerpGap(int gap, int count)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, gap)], Context(new DimensionReferenceCounter(), own: [Wall(-10000, 1)])).Count);
    }

    [Fact]
    public void SharedMergeChecksOwnWallsAtAnyPerpGap()
    {
        MergeFrame pair = MergeFrame.Create(Line(1, 0), Line(2, 50));
        var own = new[] { Wall(-10000, 1) }.ToLookup(static wall => wall.HostId);

        Assert.NotNull(RoomMergePair.GetAxisRejectionReason(pair, pair.Frame.Span, [], own));
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(1.01, 1, true)]
    [InlineData(1.99, 2, false)]
    [InlineData(2, 2, true)]
    public void SharedMergeScoreMustExceedOneAndMeetConfiguredMinimum(double score, double minimum, bool expected)
        => Assert.Equal(expected, RoomMergePair.PassesSharedMergeScore(score, minimum));

    [Fact]
    public void FiftyMillimetrePairCanMergeWithWallBetweenPenalty()
    {
        using var pairMin = new PairMinScoreScope();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 2000), Line(2, 40, length: 2000)],
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) }, [Wall(20, 100)])));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(600, 1)]
    [InlineData(599, 2)]
    public void ShiftAfterThreeWallFailuresIsRechecked(int otherWall, int count)
    {
        using var scope = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls = otherWall == 0 ? [Wall(0, 100)] : [Wall(0, 100), Wall(otherWall, 101)];
        MergeFrame pair = MergeFrame.Create(Line(1, 160), Line(2, 260));
        var result = RoomMergePair.TryShiftAwayFromWall(pair, new(walls[0], Mm(160), 300), walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId), shiftSide: 1);
        Assert.Equal(count == 1, result.Axis is not null);
        if (count == 1)
        {
            Assert.Equal(300, UnitManager.FootToWholeMm(result.Axis!.Value.PerpOffset));
        }
    }

    [Theory]
    [InlineData(150, true)]
    [InlineData(-299, false)]
    [InlineData(-300, true)]
    public void CloserPriorSameSideGapStillRequiresFullLimitOnWallCrossing(int targetMm, bool allowed)
    {
        using var scope = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls = [Wall(0, 100)];
        MergeFrame pair = MergeFrame.Create(Line(1, 150), Line(2, 250) with { AlongMin = Mm(1000), AlongMax = Mm(2000) });
        string? reason = RoomMergePair.GetAxisRejectionReason(pair, pair.CreateSpanAtOffset(Mm(targetMm)), walls,
            Array.Empty<PlanWallAxes.Axis>().ToLookup(wall => wall.HostId));
        Assert.Equal(allowed, reason is null);
    }

    [Theory]
    [InlineData(160, 160, 160)]
    [InlineData(160, 260, 210)]
    [InlineData(260, 260, 260)]
    public void EachOrdinaryAxisBelowFloorIsAvailableWhenPriorGapIsPreserved(int firstY, int secondY, int expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(1, firstY), Line(2, secondY) with { AlongMin = Mm(1000), AlongMax = Mm(2000) }],
            Context(new DimensionReferenceCounter(), [Wall(0, 100), Wall(600, 101)])));
        Assert.Equal(expected, Position(merged));
    }

    [Fact]
    public void RejectedPairLogsEveryAxisInsteadOfOnlyLastFailure()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 100), Line(2, 200)],
            Context(new DimensionReferenceCounter(), own: [Wall(-10000, 1)]));
        Assert.Equal(2, result.Count);
        string stay = DimLineJournal.Lines.First(text => text.Contains("stay axis"));
        Assert.Contains("axis 150 [wall-axis", stay);
        Assert.Contains("axis 200 [wall-axis", stay);
        Assert.DoesNotContain("axis 700", stay);
    }

    [Fact]
    public void LowScoreOfWallValidPositionDoesNotEnableShift()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 100);
        DimLineJournal.Lines.Clear();
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 660)], Context(new DimensionReferenceCounter(), [Wall(0, 100)])).Count);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("shift"));
    }

    [Fact]
    public void ValidOrdinaryPairIsChosenBeforeShiftedPair()
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 260), Line(3, 500)], Context(new DimensionReferenceCounter(), [Wall(0, 100)]));
        // Full scores merge the wider pair first; what the test pins is an ordinary axis winning without a wall shift.
        Assert.Contains("#3+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.DoesNotContain(" shift", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    private static PlanWallAxes.Axis Wall(double y, long id) => new(new XYZ(0, Mm(y), 0), XYZ.BasisX, Mm(10000), 0, id);
}
