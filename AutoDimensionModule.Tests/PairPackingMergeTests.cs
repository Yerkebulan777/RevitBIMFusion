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
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], Context(new DimensionReferenceCounter()));
        // Препятствий нет ни у склейки, ни у родителей: запас не изменился — TextMargin0.
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" DensityRows1 TextMargin0 Collinearity1 SharedFaces0 WallBetween1 ReachShare=0)"));
    }

    [Fact]
    public void EqualOptionsChooseSmallerTraceIdInBothInputOrders()
    {
        using var pairMin = new PairMinScoreScope();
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
        using var pairMin = new PairMinScoreScope();
        int[][] orders = [[2, 3, 4], [2, 4, 3], [3, 2, 4], [3, 4, 2], [4, 2, 3], [4, 3, 2]];
        foreach (int[] neighbors in orders)
        {
            var references = new DimensionReferenceCounter
            {
                // Склейка теснее родителей: TextMargin = DensityRows, а DensityRows отличается на доли миллиардной.
                PackingResult = line =>
                {
                    long maxId = line.OwnBoundaryElementIds.Max(id => id.Value);
                    double density = (maxId - 2) * 0.75e-9;
                    double depth = line.OwnBoundaryElementIds.Count > 1 ? 1 : 2;
                    return new(1, density) { Space = new(depth, 1, null) };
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
        using var pairMin = new PairMinScoreScope();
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
        // Перегородка между подписями запас не съедает: он тот же, что у родителей.
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" DensityRows1 TextMargin0 Collinearity1 SharedFaces0 WallBetween1 ReachShare=0)"));
    }

    [Fact]
    public void MergePackingUsesContourOfSecondRoom()
    {
        using var pairMin = new PairMinScoreScope();
        var first = Line(1, 0, 1000) with { Rooms = [new(new ElementId(101), 100, XYZ.Zero)] };
        var second = Line(2, 1000, 2000) with { Rooms = [new(new ElementId(102), 100, XYZ.Zero)] };
        var references = new DimensionReferenceCounter();
        references.RoomBoundaries[new ElementId(101)] = [];
        references.RoomBoundaries[new ElementId(102)] = [new(new(-10, 200 / 304.8), new(30, 200 / 304.8))];

        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([first, second], Context(references));

        // Без контура второй комнаты склейка была бы свободной (TextMargin1); с ним — как второй родитель.
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains(" TextMargin0 Collinearity"));
    }

    // Склейка 10 меряется полностью: параллельные стены PerpendicularOnly сняты внутри этапа (Fresh), а не только Settle после него. Порядок внутри Fresh — DimLineContextTests.
    [Fact]
    public void LongMergeScoresMergedLineAfterParallelStrip()
    {
        using var pairMin = new PairMinScoreScope();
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

    // Проводка Greedy: свои стены склейки исключаются из запасной границы — у склейки и у обоих родителей.
    // Без исключения ящик своей стены спереди ограничил бы глубину (линия без помещений). Глубина видна в отказе pair-score при пороге 5.
    [Fact]
    public void MergeExcludesOwnWallsFromTextBufferFallback()
    {
        PlanWallAxes.Axis Box(long host) => new(
            new XYZ(0, 0, 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(100), host);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [Box(1), Box(2)], new TraceIds());

        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], context);

        Assert.Equal(2, merged.Count);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" TextMargin0 ")
            && text.Contains("packing rows 1 depth max") && text.Contains("parents gap max/max"));
    }

    [Fact]
    public void NearbyLiveDimLineLimitsTextBufferOfAnotherPair()
    {
        DimLine other = Line(3, 0, 2000) with { PerpOffset = UnitManager.MmToFoot(200) };
        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000), other], Context(new DimensionReferenceCounter()));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("#2 pair-score")
            && text.Contains("depth 200") && text.Contains("dimline #3") && text.Contains("parents gap"));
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