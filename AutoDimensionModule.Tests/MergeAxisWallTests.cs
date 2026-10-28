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
        using var pairMin = new PairMinScoreScope();
        List<PlanWallAxes.Axis> walls = [];
        if (front > 0)
        {
            walls.Add(Wall(500 + front, 100));
        }
        if (back > 0)
        {
            walls.Add(Wall(500 - back, 101));
        }
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Math.Abs(UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y) - target) < 1 ? 1 : -1),
        };
        DimLine first = Line(1, 0, length: 9000);
        DimLine second = Line(2, -1000, -1, length: 9000);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(references, walls)));
        Assert.Equal(expectedSign, merged.ShiftNormal.Y, 6);
        Assert.Equal(target, UnitManager.FootToWholeMm(merged.PerpOffset * merged.ShiftNormal.Y));
    }

    [Theory]
    [InlineData(-1000, 500)]
    [InlineData(-1001, 0)]
    public void RejectsHigherScoringAxisBeyondOwnWallMaximum(int ownWall, int expected)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, UnitManager.FootToWholeMm(line.PerpOffset) switch { 1000 => 1, 500 => 0.9, _ => 0.4 }),
        };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 1000)], Context(references, own: [Wall(ownWall, 1)])));
        Assert.Equal(expected, UnitManager.FootToWholeMm(merged.PerpOffset));
    }

    [Theory]
    [InlineData(50, 1)]
    [InlineData(51, 2)]
    public void FiftyMillimetreExceptionSkipsOwnWallRuleOnlyWithinBoundary(int gap, int count)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, gap)], Context(references, own: [Wall(-10000, 1)])).Count);
    }

    [Fact]
    public void FiftyMillimetrePairCanMergeWithWallBetweenPenalty()
    {
        using var pairMin = new PairMinScoreScope();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 2000), Line(2, 40, length: 2000)],
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) }, [Wall(20, 100)])));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(800, 1)]
    [InlineData(600, 2)]
    public void ShiftAfterThreeWallFailuresIsRechecked(int otherWall, int count)
    {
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
    [InlineData(160)]
    [InlineData(210)]
    [InlineData(260)]
    public void EachOrdinaryAxisBelowFloorIsAvailableWhenPriorGapIsPreserved(int target)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, UnitManager.FootToWholeMm(line.PerpOffset) == target ? 1 : -1),
        };
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 260)],
            Context(references, [Wall(0, 100), Wall(600, 101)])));
        Assert.Equal(target, UnitManager.FootToWholeMm(merged.PerpOffset));
    }

    [Fact]
    public void RejectedPairLogsEveryAxisInsteadOfOnlyLastFailure()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 100), Line(2, 200)],
            Context(new DimensionReferenceCounter(), own: [Wall(-10000, 1)]));
        Assert.Equal(2, result.Count);
        string stay = DimLineJournal.Lines.First(text => text.Contains("stay axis"));
        Assert.Contains("axis 200 [wall-axis", stay);
        Assert.Contains("axis 150 [wall-axis", stay);
        Assert.Contains("axis 100 [wall-axis", stay);
    }

    [Fact]
    public void LowScoreOfWallValidPositionDoesNotEnableShift()
    {
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, UnitManager.FootToWholeMm(line.PerpOffset) == 300 ? 1 : -1),
        };
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 660)], Context(references, [Wall(0, 100)])).Count);
    }

    [Fact]
    public void ValidOrdinaryPairIsChosenBeforeHigherScoringShiftedPair()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset - Mm(160)) < 1e-8 ? 1 : -1) };
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 160), Line(2, 260), Line(3, 500)], Context(references, [Wall(0, 100)]));
        Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.DoesNotContain(" shift", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    private static PlanWallAxes.Axis Wall(double y, long id) => new(new XYZ(0, Mm(y), 0), XYZ.BasisX, Mm(10000), 0, id);
}
