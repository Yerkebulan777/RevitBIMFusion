using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairPackingMergeTests
{
    [Fact]
    public void MergeLogIncludesPackingBonuses()
    {
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], Context(new DimensionReferenceCounter()));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" t1 f1 v1 b0 ReachShare=0)"));
    }

    [Fact]
    public void EqualOptionsChooseSmallerTraceIdInBothInputOrders()
    {
        foreach (int[] neighbors in new[] { new[] { 3, 2 }, new[] { 2, 3 } })
        {
            DimLineJournal.Lines.Clear();
            RoomLineMerger.Merge([Line(1, 0, 1000), .. neighbors.Select(id => Line(id, 0, 1000))], Context(new DimensionReferenceCounter()));
            Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
    }

    [Fact]
    public void NearlyEqualOptionsChooseAgainstMaximumScoreInEveryInputOrder()
    {
        int[][] orders = [[2, 3, 4], [2, 4, 3], [3, 2, 4], [3, 4, 2], [4, 2, 3], [4, 3, 2]];
        foreach (int[] neighbors in orders)
        {
            var references = new DimensionReferenceCounter
            {
                PackingResult = line =>
                {
                    long maxId = line.OwnBoundaryElementIds.Max(id => id.Value);
                    double density = (maxId - 2) * 0.75e-9;
                    return new(1, density, 1);
                },
            };
            DimLineJournal.Lines.Clear();
            RoomLineMerger.Merge([Line(1, 0, 1000), .. neighbors.Select(id => Line(id, 0, 1000))], Context(references));
            Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
    }
    [Fact]
    public void MergeAcrossRoomsKeepsWallBonusWhenPartitionIsBetweenTexts()
    {
        var first = Line(1, 0, 304.8) with { Rooms = [new(new ElementId(101), 100, XYZ.Zero)] };
        var second = Line(2, 304.8, 3048) with { Rooms = [new(new ElementId(102), 100, XYZ.Zero)] };
        var partition = new PairTextPacking.Segment(new(1, -0.5), new(1, 10));
        PairTextPacking.Segment[] firstBoundary = [partition, new(new(0, -0.5), new(0, 10)), new(new(0, -0.5), new(1, -0.5))];
        PairTextPacking.Segment[] secondBoundary = [partition, new(new(10, -0.5), new(10, 10)), new(new(1, -0.5), new(10, -0.5))];
        var references = new DimensionReferenceCounter();
        references.RoomBoundaries[new ElementId(101)] = firstBoundary;
        references.RoomBoundaries[new ElementId(102)] = secondBoundary;
        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([first, second], Context(references));
        DimLine mergedLine = Assert.Single(merged);
        Assert.Equal(2, mergedLine.Rooms.Count);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" t1 f1 v1 b0 ReachShare=0)"));
    }

    [Fact]
    public void MergePackingUsesContourOfSecondRoom()
    {
        var first = Line(1, 0, 1000) with { Rooms = [new(new ElementId(101), 100, XYZ.Zero)] };
        var second = Line(2, 1000, 2000) with { Rooms = [new(new ElementId(102), 100, XYZ.Zero)] };
        var references = new DimensionReferenceCounter();
        references.RoomBoundaries[new ElementId(101)] = [];
        references.RoomBoundaries[new ElementId(102)] = [new(new(-10, 200 / 304.8), new(30, 200 / 304.8))];

        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([first, second], Context(references));

        Assert.Contains(DimLineJournal.Lines, text => text.Contains("f-1"));
    }

    // Склейка 10 меряется полностью: параллельные стены PerpendicularOnly сняты внутри этапа (Fresh), а не только Settle после него. Порядок внутри Fresh — DimLineContextTests.
    [Fact]
    public void LongMergeScoresMergedLineAfterParallelStrip()
    {
        PlanWallAxes.Axis Parallel(long host) => new(new XYZ(0, UnitManager.MmToFoot(500), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, host);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [Parallel(1), Parallel(2)], [], new TraceIds());
        DimLine first = Line(1, 0, 1000) with { PerpendicularOnly = true };
        DimLine second = Line(2, 1000, 2000) with { PerpendicularOnly = true };

        DimLineJournal.Lines.Clear();
        DimLine merged = Assert.Single(RoomLineMerger.Merge([first, second], context));

        Assert.Empty(merged.BoundaryElementIds);
        Assert.Equal([1L, 2L], merged.StrippedIds.OrderBy(static id => id));
        Assert.NotNull(merged.Score);
    }

    // Проводка Greedy: свои стены склейки исключаются из запасной границы.
    // Без исключения ящик своей стены спереди давал f = 0 (линия без помещений).
    [Fact]
    public void MergeExcludesOwnWallsFromTextBufferFallback()
    {
        PlanWallAxes.Axis Box(long host) => new(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(100), host);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Box(1), Box(2)], new TraceIds());

        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], context);

        Assert.Single(merged);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" f1 v1 b0 ReachShare=0)"));
    }

    [Fact]
    public void NearbyLiveDimLineLimitsTextBufferOfAnotherPair()
    {
        DimLine other = Line(3, 0, 2000) with { PerpOffset = UnitManager.MmToFoot(200) };
        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000), other], Context(new DimensionReferenceCounter()));
        Assert.Single(merged);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("#2 pair-score") && text.Contains("f-1")
            && text.Contains("depth 200") && text.Contains("dimline #3"));
    }
    private static DimLineContext Context(DimensionReferenceCounter references) => new(new View(), references, [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to)
    {
        double alongMin = UnitManager.MmToFoot(from);
        double alongMax = UnitManager.MmToFoot(to);
        return new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, 0, [])
        {
            TraceId = id,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(id)],
        };
    }
}