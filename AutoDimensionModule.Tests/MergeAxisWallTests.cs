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
    [InlineData(2000, 4000, 0)]
    [InlineData(2000, 4000, 500)]
    [InlineData(2000, 4000, 1000)]
    [InlineData(4000, 2000, 0)]
    [InlineData(0, 2000, 500)]
    [InlineData(2000, 0, 500)]
    [InlineData(0, 0, 500)]
    [InlineData(2000, 2000, 500)]
    [InlineData(1000, 2000, 500)]
    [InlineData(1000, 0, 500)]
    [InlineData(1000, 500, 500)]
    public void OpposingNormalIsChosenAtMidpointBeforeAllPositions(int front, int back, int target)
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
            PackingResult = line => F(line, Math.Abs(UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y) - target) < 1 ? 1 : 0),
        };
        DimLine first = Line(1, 0, length: 9000);
        DimLine second = Line(2, -1000, -1, length: 9000);
        DimLine merged = Assert.Single(RoomLineMerger.Merge([first, second], Context(references, walls)));
        // Вверх глубже 1500 мм (или стены нет) — вверх; иначе больший зазор, стены нет — ∞.
        int expectedSign = front == 0 || front > 1500 ? 1 : back == 0 || back > front ? -1 : 1;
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
        DimLine merged = Assert.Single(RoomLineMerger.Merge([Line(1, 0), Line(2, 1000)], Context(references, own: [Wall(ownWall, 1)])));
        Assert.Equal(expected, UnitManager.FootToWholeMm(merged.PerpOffset));
    }

    [Theory]
    [InlineData(50, 1)]
    [InlineData(51, 2)]
    public void FiftyMillimetreExceptionSkipsOwnWallRuleOnlyWithinBoundary(int gap, int count)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, 1) };
        Assert.Equal(count, RoomLineMerger.Merge([Line(1, 0), Line(2, gap)], Context(references, own: [Wall(-10000, 1)])).Count);
    }

    [Fact]
    public void FiftyMillimetrePairCanMergeWithWallBetweenPenalty()
    {
        using var pairMin = new PairMinScoreScope();
        Assert.Single(RoomLineMerger.Merge([Line(1, 0, length: 2000), Line(2, 40, length: 2000)],
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, 1) }, [Wall(20, 100)])));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(800, 1)]
    [InlineData(600, 2)]
    public void ShiftAfterThreeWallFailuresIsRechecked(int otherWall, int count)
    {
        PlanWallAxes.Axis[] walls = otherWall == 0 ? [Wall(0, 100)] : [Wall(0, 100), Wall(otherWall, 101)];
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.Merge([Line(1, 160), Line(2, 260)],
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, 1) }, walls));
        Assert.Equal(count, result.Count);
        if (count == 1)
        {
            Assert.Equal(300, UnitManager.FootToWholeMm(result[0].PerpOffset));
            Assert.Contains("shift", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
    }

    [Fact]
    public void LowScoreOfWallValidPositionDoesNotEnableShift()
    {
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, UnitManager.FootToWholeMm(line.PerpOffset) == 300 ? 1 : -1),
        };
        Assert.Equal(2, RoomLineMerger.Merge([Line(1, 160), Line(2, 500)], Context(references, [Wall(0, 100)])).Count);
    }

    [Fact]
    public void ValidOrdinaryPairIsChosenBeforeHigherScoringShiftedPair()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, 1) };
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 160), Line(2, 260), Line(3, 500)], Context(references, [Wall(0, 100)]));
        Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.DoesNotContain(" shift", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    private static PlanWallAxes.Axis Wall(double y, long id) => new(new XYZ(0, Mm(y), 0), XYZ.BasisX, Mm(10000), 0, id);
}
