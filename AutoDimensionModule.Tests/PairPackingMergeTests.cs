using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairPackingMergeTests
{
    [Theory]
    [InlineData(6, true)]
    [InlineData(6.000001, false)]
    public void PairUpperBoundEqualToMinimumStillMeasuresEveryAllowedAxis(double minimum, bool measured)
    {
        double previous = DimensionThresholds.MergePairMinScore;
        int mergedMeasurements = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    mergedMeasurements++;
                }

                return [];
            },
        };
        DimensionThresholds.MergePairMinScore = minimum;
        try
        {
            RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 0, 1000)], Context(references));

            Assert.Equal(measured, mergedMeasurements > 0);
        }
        finally
        {
            DimensionThresholds.MergePairMinScore = previous;
        }
    }

    [Fact]
    public void ImpossiblePairScoreSkipsMergedGeometryAndTextMeasurements()
    {
        double previous = DimensionThresholds.MergePairMinScore;
        int mergedMeasurements = 0;
        int textMeasurements = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    mergedMeasurements++;
                }

                return [];
            },
            PackingResult = _ =>
            {
                textMeasurements++;
                return default;
            },
        };
        DimensionThresholds.MergePairMinScore = 8;
        try
        {
            var result = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], Context(references));

            Assert.Equal(2, result.Count);
            Assert.Equal(0, mergedMeasurements);
            Assert.Equal(0, textMeasurements);
        }
        finally
        {
            DimensionThresholds.MergePairMinScore = previous;
        }
    }

    [Fact]
    public void AnalysisUsesForecastFromTheReturnedMeasurementAndKeepsEmptyResultsEmpty()
    {
        LabelQuad[] forecast = [new(new(5, 42), new(1, 0), 1, 1)];
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => line.TraceId == 1 ? new(1, 1) { Forecast = forecast } : default,
        };
        DimLineJournal.AnalysisDebugEnabled = true;
        try
        {
            var result = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 100000, 101000)], Context(references));

            Assert.Same(forecast, result.Single(line => line.TraceId == 1).TextForecast);
            Assert.Empty(result.Single(line => line.TraceId == 2).TextForecast);
        }
        finally
        {
            DimLineJournal.AnalysisDebugEnabled = false;
        }
    }

    [Fact]
    public void MergeLogIncludesPackingBonuses()
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000)], Context(new DimensionReferenceCounter()));
        // Препятствий нет ни у склейки, ни у родителей: запас не изменился — TextMargin=0.
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" + TextMargin=0; DensityRows=1 (вне суммы)) ReachShare=0)"));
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
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" + TextMargin=0; DensityRows=1 (вне суммы)) ReachShare=0)"));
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

        // Без контура второй комнаты склейка была бы свободной (TextMargin=1); с ним — как второй родитель.
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains(" + TextMargin=0;"));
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
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("merge-score") && text.Contains(" + TextMargin=0;")
            && text.Contains("packing rows 1 depth max") && text.Contains("parents gap max/max"));
    }

    [Fact]
    public void NearbyLiveDimLineLimitsTextBufferOfAnotherPair()
    {
        DimLine other = Line(3, 0, 2000) with { PerpOffset = UnitManager.MmToFoot(200) };
        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000), other], Context(new DimensionReferenceCounter()));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("#2 merge-score")
            && text.Contains("depth 200") && text.Contains("dimline #3") && text.Contains("parents gap"));
    }
    [Theory]
    [InlineData(false, 1, 2000, 1000, 1618, "1")]
    [InlineData(false, -1, 2000, 1000, 1618, "1")]
    [InlineData(true, 1, 2000, 1000, 1618, "1")]
    [InlineData(true, -1, 2000, 1000, 1618, "1")]
    [InlineData(false, 1, 4000, 1000, 1618, "1")]
    [InlineData(false, 1, 2000, 1618, 1000, "1")]
    [InlineData(false, 1, 2000, 1000, 1000, "0.5")]
    [InlineData(false, 1, 2000, 1000, 0, "0")]
    public void MergeProportionUsesPositionBetweenWalls(bool vertical, int side, double lengthMm, double forwardMm, double backwardMm, string expected)
    {
        using var pairMin = new PairMinScoreScope();
        XYZ direction = vertical ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0);
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double offsetMm) => new(direction * -10 + normal * UnitManager.MmToFoot(offsetMm), direction, 100, 0);
        PlanWallAxes.Axis[] walls = backwardMm > 0 ? [Wall(forwardMm), Wall(-backwardMm)] : [Wall(forwardMm)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());
        DimLine first = Line(1, 0, lengthMm / 2) with { Direction = direction, ShiftNormal = normal };
        DimLine second = Line(2, lengthMm / 2, lengthMm) with { Direction = direction, ShiftNormal = normal };

        DimLineJournal.Lines.Clear();
        Assert.Single(RoomLineMerger.Merge([first, second], context));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains("(Proportion=" + expected + " + Length="));
    }

    [Theory]
    [InlineData(false, 1, false)]
    [InlineData(false, -1, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, -1, false)]
    [InlineData(false, 1, true)]
    public void MergeProportionUsesMeanDepthOverWholeLine(bool vertical, int side, bool openHalf)
    {
        using var pairMin = new PairMinScoreScope();
        XYZ direction = vertical ? XYZ.BasisY : XYZ.BasisX;
        XYZ normal = vertical ? new XYZ(side, 0, 0) : new XYZ(0, side, 0);
        PlanWallAxes.Axis Wall(double fromMm, double toMm, double depthMm) => new(
            direction * UnitManager.MmToFoot(fromMm) + normal * UnitManager.MmToFoot(depthMm),
            direction, UnitManager.MmToFoot(toMm - fromMm), 0);
        // Спереди средняя глубина 1000 мм; при открытой половине — (500 + 5000) / 2 = 2750 мм.
        PlanWallAxes.Axis[] walls = openHalf
            ? [Wall(0, 1000, 500), Wall(0, 2000, -4450)]
            : [Wall(0, 1000, 500), Wall(1000, 2000, 1500), Wall(0, 2000, -1618)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());
        DimLine first = Line(1, 0, 1000) with { Direction = direction, ShiftNormal = normal };
        DimLine second = Line(2, 1000, 2000) with { Direction = direction, ShiftNormal = normal };

        DimLineJournal.Lines.Clear();
        Assert.Single(RoomLineMerger.Merge([first, second], context));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("→") && text.Contains("(Proportion=1 + Length="));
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
