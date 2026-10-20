using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PairTextPackingTests
{
    private static readonly LabelMetrics Metrics = new(0.1, 0.3) { TextOffset = 0.03 };
    private static readonly PairTextPacking.Frame Frame = new(new LabelPoint(1, 0), new LabelPoint(0, 1), 0);

    [Fact]
    public void SparseChainNeedsOneRowAndHasFullBonuses()
    {
        var result = Evaluate(new PairTextPacking(), [0, 10, 20], Frame, Metrics, []);
        Assert.Equal(1, result.Rows);
        Assert.Equal(1, result.DensityRows);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void DenseChainSaturatesAtEighthRow()
    {
        double[] refs = [.. Enumerable.Range(0, 10).Select(i => i * 0.001)];
        var result = Evaluate(new PairTextPacking(), refs, Frame, Metrics, []);
        Assert.Equal(8, result.Rows);
        Assert.Equal(-1, result.DensityRows);
    }

    [Fact]
    public void DuplicateReferencesDoNotProduceExtraTexts()
    {
        var result = Evaluate(new PairTextPacking(), [0, 0, 10, 10, 20], Frame, Metrics, []);
        Assert.Equal(1, result.Rows);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChainWithoutDistinctReferencesHasNoBonuses(int count)
    {
        double[] references = Enumerable.Repeat(0d, count).ToArray();
        var result = Evaluate(new PairTextPacking(), references, Frame, Metrics, [Wall(0)]);
        Assert.Equal(0, result.Rows);
        Assert.Equal(0, result.DensityRows);
        Assert.Equal(default, result.Space);
    }

    [Theory]
    [InlineData(250)]
    [InlineData(375)]
    [InlineData(500)]
    [InlineData(750)]
    public void GapIsMeasuredAfterTextStack(double gapMm)
    {
        double y = Metrics.TextOffset - Metrics.BottomOffset + Metrics.Height + gapMm / 304.8;
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(y)]);
        Assert.Equal(gapMm, GapMm(result), 6);
    }

    [Fact]
    public void EndWallsOutsideTextStripDoNotBlock()
    {
        PairTextPacking.Segment[] ends = [new(new(0, 0), new(0, 10)), new(new(10, 0), new(10, 10))];
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, ends);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void CrossingWallInTextStripHasZeroClearance()
    {
        var crossing = new PairTextPacking.Segment(new(5, -1), new(5, 1));
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [crossing]);
        Assert.True(GapMm(result) <= 250);
    }

    [Fact]
    public void BackSideWallDoesNotLimitBuffer()
    {
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(-650 / 304.8)]);
        Assert.True(GapMm(result) >= 750);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(45)]
    [InlineData(89.9)]
    [InlineData(90)]
    [InlineData(135)]
    public void RotatingSceneKeepsFactors(double degrees)
    {
        double angle = degrees * Math.PI / 180;
        double alongX = Math.Cos(angle);
        double alongY = Math.Sin(angle);
        var along = new LabelPoint(alongX, alongY);
        LabelPoint normal = along.Perp;
        var frame = new PairTextPacking.Frame(along, normal, 8);
        double y = 8 + Metrics.TextOffset - Metrics.BottomOffset + Metrics.Height + 500 / 304.8;
        LabelPoint start = along * -10 + normal * y;
        LabelPoint end = along * 30 + normal * y;
        var wall = new PairTextPacking.Segment(start, end);
        var result = Evaluate(new PairTextPacking(), [0, 10, 20], frame, Metrics, [wall]);
        Assert.Equal(1, result.DensityRows);
        Assert.Equal(500, GapMm(result), 6);
    }

    [Fact]
    public void ReusingBuffersDoesNotRetainOldRowsOrSpan()
    {
        var scorer = new PairTextPacking();
        Evaluate(scorer, [.. Enumerable.Range(0, 10).Select(i => i * 0.001)], Frame, Metrics, []);
        var result = Evaluate(scorer, [0, 10], Frame, Metrics, [new(new(15, 0), new(15, 1))]);
        Assert.Equal(1, result.Rows);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void RowsAreOnlyLoggedAndBufferIsAdditive()
    {
        var merge = new DimLineScore(0, 0, 0, 0) with { DensityRows = 0.5, TextMargin = 0.25 };
        Assert.Equal(0.25, merge.Total - merge.WithoutResult().Total);
        Assert.Contains("TextMargin=0.25; DensityRows=0.5 (вне суммы)", merge.ResultFactors());
    }

    // f: запас готовой цепочки против худшего родителя в целых мм. Больше — 1, столько же — 0, меньше — t готовой.
    [Theory]
    [InlineData(600, 400, 500, 0, 1)]
    [InlineData(400, 400, 500, 0, 0)]
    [InlineData(400.4, 400, 500, 0, 0)]
    [InlineData(300, 400, 500, 0, 1)]
    [InlineData(300, 400, 500, 1, 0.5)]
    [InlineData(300, 400, 500, 3, -0.5)]
    [InlineData(300, 400, 500, 6, -1)]
    public void MarginShareComparesWithWorseParent(double joinedMm, double leftMm, double rightMm, int extraRows, double expected)
    {
        int rows = 1 + extraRows;
        double density = Math.Max(-1, 1 - (rows - 1) / 2.0);
        Assert.Equal(expected, PairTextPacking.MarginShare(Margin(joinedMm, rows, density), Margin(leftMm), Margin(rightMm)), 9);
    }

    [Fact]
    public void MarginShareSkipsParentWithoutTextAndCapsOpenSpace()
    {
        PairTextPacking.Result open = Margin(double.PositiveInfinity);
        Assert.Equal(1, PairTextPacking.MarginShare(Margin(500), default, Margin(400)));
        Assert.Equal(0, PairTextPacking.MarginShare(Margin(500), default, default));
        Assert.Equal(0, PairTextPacking.MarginShare(default, Margin(400), Margin(400)));
        Assert.Equal(0, PairTextPacking.MarginShare(open, open, open));
        Assert.Equal(1, PairTextPacking.MarginShare(open, open, Margin(400)));
        Assert.Equal(-1, PairTextPacking.MarginShare(Margin(400, rows: 5, density: -1), open, open));
        // Дальняя стена за пределом PairWallBufferMaxMm (750) равна свободному месту.
        Assert.Equal(0, PairTextPacking.MarginShare(Margin(3000), open, open));
        Assert.Equal(0, PairTextPacking.MarginShare(open, Margin(750), Margin(2000)));
        Assert.Equal(-1, PairTextPacking.MarginShare(Margin(749, rows: 5, density: -1), open, open));
    }

    private static PairTextPacking.Result Margin(double gapMm, int rows = 1, double density = 1)
        => new PairTextPacking.Result(rows, density)
        {
            Space = new(double.IsPositiveInfinity(gapMm) ? gapMm : gapMm / 304.8 + 1, 1, null),
        };

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void RowScaleDropsHalfPerRowToMinusOne(int rows)
    {
        int referenceCount = rows;
        double[] refs = [-10, .. Enumerable.Range(0, referenceCount).Select(i => i * 0.01), 10];
        var result = Evaluate(new PairTextPacking(), refs, Frame, Metrics, []);
        Assert.Equal(rows, result.Rows);
        double expected = Math.Max(-1, 1 - (rows - 1) / 2d);
        Assert.Equal(expected, result.DensityRows, 9);
    }

    [Fact]
    public void ClippingIgnoresWallCrossingOutsideTextStrip()
    {
        var wall = new PairTextPacking.Segment(new(0, -1), new(10, 10));
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [wall]);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void WarmScorerDoesNotAllocate()
    {
        var scorer = new PairTextPacking();
        double[] refs = [0, 10, 20];
        PairTextPacking.Segment[] boundary = [Wall(10)];
        int[] characters = [3, 3];
        scorer.Evaluate(refs, Frame, Metrics, boundary, characters);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            scorer.Evaluate(refs, Frame, Metrics, boundary, characters);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void EqualWallThresholdsDoNotProduceNaN()
    {
        double oldMin = DimensionThresholds.PairWallBufferMinMm;
        double oldMax = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMinMm = 0;
            DimensionThresholds.PairWallBufferMaxMm = 0;
            double y = Metrics.TextOffset - Metrics.BottomOffset + Metrics.Height;
            var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(y)]);
            Assert.Equal(0, result.Space.GapFt, 9);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = oldMin;
            DimensionThresholds.PairWallBufferMaxMm = oldMax;
        }
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(5, 3)]
    public void FormattedValueControlsRowCount(int characters, int expectedRows)
    {
        double length = 800 / 304.8;
        double glyphHeight = 250 / 304.8;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        double end = 2 * length;
        var result = new PairTextPacking().Evaluate([-10, 0, length, end, 20], Frame, metrics, [], [3, characters, characters, 3]);
        Assert.Equal(expectedRows, result.Rows);
        double expected = expectedRows >= 4 ? -1 : 1 - (expectedRows - 1) / 2d;
        Assert.Equal(expected, result.DensityRows, 9);
    }

    [Fact]
    public void FormattedValueExpandsOccupiedStrip()
    {
        double length = 800 / 304.8;
        double glyphHeight = 250 / 304.8;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        var wall = new PairTextPacking.Segment(new(-0.02, -1), new(-0.02, 1));
        var scorer = new PairTextPacking();
        var shortText = scorer.Evaluate([-10, 0, length, 10], Frame, metrics, [wall], [3, 3, 3]);
        var formattedText = scorer.Evaluate([-10, 0, length, 10], Frame, metrics, [wall], [3, 5, 3]);
        Assert.True(GapMm(shortText) >= 750);
        Assert.True(GapMm(formattedText) < 750);
        Assert.Equal(wall, formattedText.Space.Obstacle);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5.5, -1)]
    public void PartitionOnlyBlocksWhenItCrossesText(double along, double expected)
    {
        var partition = new PairTextPacking.Segment(new(along, -1), new(along, 1));
        var result = Evaluate(new PairTextPacking(), [0, 1, 10], Frame, Metrics, [partition]);
        Assert.Equal(expected == 1, GapMm(result) >= 750);
        Assert.Equal(expected == 1 ? null : partition, result.Space.Obstacle);
    }

    [Fact]
    public void AlongPitchDoesNotExpandWallStrip()
    {
        var wall = new PairTextPacking.Segment(new(0.67, -1), new(0.67, 1));
        var result = Evaluate(new PairTextPacking(), [0, 1], Frame, Metrics, [wall]);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void ReusingBuffersDoesNotRetainOldTextStrips()
    {
        var scorer = new PairTextPacking();
        Evaluate(scorer, [0, 1, 10], Frame, Metrics, []);
        var result = Evaluate(scorer, [0, 10], Frame, Metrics, [new(new(0.5, -1), new(0.5, 1))]);
        Assert.True(GapMm(result) >= 750);
    }

    [Theory]
    [InlineData(-0.1, 0.03)]
    [InlineData(0, 0.03)]
    [InlineData(0.02, 0.03)]
    [InlineData(0.1, 0.1)]
    public void TypeOffsetUsesLargerGapWithoutAddingIt(double typeOffset, double expectedOffset)
    {
        LabelMetrics metrics = Metrics.WithTextOffset(typeOffset);
        Assert.Equal(expectedOffset, metrics.TextOffset, 9);
        double wallY = expectedOffset - Metrics.BottomOffset + Metrics.Height + 500 / 304.8;
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, metrics, [Wall(wallY)]);
        Assert.Equal(500, GapMm(result), 6);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    public void ForecastStripsNeverStartBelowTheAxis(double typeOffset)
    {
        // Как PackingMetrics: отступ типа в нижнем паде эталона плюс подъём TextOffset.
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight: 1, typeOffset: typeOffset).WithTextOffset(typeOffset);
        var scorer = new PairTextPacking();
        LabelQuad[] quads = scorer.Evaluate([0, 10], Frame, metrics, [Wall(10)], [3], includeForecast: true).Forecast;
        Assert.NotEmpty(quads);
        Assert.All(quads, quad => Assert.True(quad.Center.Y - quad.HalfHeight >= -1e-9, $"низ {quad.Center.Y - quad.HalfHeight} ниже оси"));
    }

    [Fact]
    public void PackedChainCanCheckSeveralRoomBoundaries()
    {
        var scorer = new PairTextPacking();
        var packing = scorer.Evaluate([0, 1, 10], Frame, Metrics, [], [3, 3]);
        var partition = new PairTextPacking.Segment(new(1, -1), new(1, 10));
        PairTextPacking.BufferSpace openRoom = scorer.MeasureSpace(Frame, Metrics, [partition, Wall(-0.5)], packing.Rows);
        double wallY = Metrics.TextOffset - Metrics.BottomOffset + Metrics.Height + 500 / 304.8;
        PairTextPacking.BufferSpace limitedRoom = scorer.MeasureSpace(Frame, Metrics, [partition, Wall(wallY)], packing.Rows);
        Assert.Equal(1, packing.Rows);
        Assert.Equal(1, packing.DensityRows);
        Assert.True(double.IsPositiveInfinity(openRoom.DepthFt));
        Assert.Equal(500, limitedRoom.GapFt * 304.8, 6);
    }

    [Fact]
    public void InvalidFrameClearsPreviousPacking()
    {
        var scorer = new PairTextPacking();
        _ = scorer.Evaluate([0, 10], Frame, Metrics, [], [3]);
        var invalid = new PairTextPacking.Frame(default, Frame.Normal, 0);
        var packing = scorer.Evaluate([0, 10], invalid, Metrics, [], [3]);
        Assert.Equal(default, packing);
        Assert.Equal(default, scorer.MeasureSpace(Frame, Metrics, [], packing.Rows));
    }

    [Fact]
    public void ForecastBelongsToItsEvaluationWhenScorerIsReused()
    {
        var scorer = new PairTextPacking();
        var first = scorer.Evaluate([0, 10], Frame, Metrics, [Wall(10)], [3], includeForecast: true);
        var otherFrame = Frame with { Offset = 20 };
        var second = scorer.Evaluate([0, 10], otherFrame, Metrics, [Wall(30)], [3], includeForecast: true);
        var empty = scorer.Evaluate([], Frame, Metrics, [], [], includeForecast: true);

        Assert.NotEmpty(first.Forecast);
        Assert.NotEmpty(second.Forecast);
        Assert.All(first.Forecast, quad => Assert.True(quad.Center.Y < 20));
        Assert.All(second.Forecast, quad => Assert.True(quad.Center.Y >= 20));
        Assert.Empty(empty.Forecast);
        Assert.Empty(default(PairTextPacking.Result).Forecast);
    }

    [Fact]
    public void ForecastIsOnlyCreatedWhenRequested()
    {
        var scorer = new PairTextPacking();
        var debug = scorer.Evaluate([0, 10], Frame, Metrics, [Wall(10)], [3], includeForecast: true);
        var regular = scorer.Evaluate([0, 10], Frame, Metrics, [Wall(10)], [3]);

        Assert.NotEmpty(debug.Forecast);
        Assert.Empty(regular.Forecast);
        Assert.Equal(debug.Rows, regular.Rows);
        Assert.Equal(debug.Space, regular.Space);
    }

    [Fact]
    public void EarlyForecastContainsOnlyReserveBandWithoutApproximateTextFrames()
    {
        var result = new PairTextPacking().Evaluate([0, 0.1, 10], Frame, Metrics, [Wall(10)], [3, 3], includeForecast: true);

        LabelQuad band = Assert.Single(result.Forecast);
        Assert.Equal(result.Space.DepthFt, band.HalfHeight * 2, 9);
        Assert.Equal(0, band.Center.Y - band.HalfHeight, 9);
        Assert.Empty(new PairTextPacking().Evaluate([0, 10], Frame, Metrics, [], [3], includeForecast: true).Forecast);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortChainEdgeMovesOutwardBeforeCheckingWall(bool atEnd)
    {
        double[] references = atEnd ? [0, 9.9, 10] : [0, 0.1, 10];
        double x = atEnd ? 10 : 0;
        var wall = new PairTextPacking.Segment(new(x, -1), new(x, 10));
        var result = Evaluate(new PairTextPacking(), references, Frame, Metrics, [wall]);
        Assert.Equal(1, result.Rows);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void InternalShortTextUsesNormalRowWithoutAlongEscape()
    {
        var wall = new PairTextPacking.Segment(new(10, -1), new(10, 10));
        var result = Evaluate(new PairTextPacking(), [0, 10, 10.1, 20], Frame, Metrics, [wall]);
        Assert.Equal(2, result.Rows);
        Assert.Equal(0.5, result.DensityRows);
        Assert.True(GapMm(result) < 750);
        Assert.Equal(wall, result.Space.Obstacle);
    }

    [Fact]
    public void ShiftedChainEdgeStillChecksWallAtItsNewPosition()
    {
        var wall = new PairTextPacking.Segment(new(-10, 0.05), new(0, 0.05));
        var result = Evaluate(new PairTextPacking(), [0, 0.1, 10], Frame, Metrics, [wall]);
        Assert.True(GapMm(result) < 750);
        Assert.Equal(wall, result.Space.Obstacle);
    }

    [Fact]
    public void DuplicateEndReferencesDoNotHideShortChainEdges()
    {
        var wall = new PairTextPacking.Segment(new(0, -1), new(0, 10));
        var result = Evaluate(new PairTextPacking(), [0, 0, 0.1, 10, 10], Frame, Metrics, [wall]);
        Assert.Equal(1, result.Rows);
        Assert.True(GapMm(result) >= 750);
    }

    [Fact]
    public void ChainEdgeTriesFurtherOutwardSlotsAgainstAllWallsTogether()
    {
        var near = new PairTextPacking.Segment(new(-0.2, -1), new(-0.2, 10));
        var far = new PairTextPacking.Segment(new(-0.45, -1), new(-0.45, 10));
        var scorer = new PairTextPacking();
        var free = Evaluate(scorer, [0, 0.1, 10], Frame, Metrics, [near]);
        var blocked = Evaluate(scorer, [0, 0.1, 10], Frame, Metrics, [near, far]);
        Assert.True(GapMm(free) >= 750);
        Assert.True(GapMm(blocked) < 750);
        Assert.NotNull(blocked.Space.Obstacle);
    }

    [Fact]
    public void GapUsesHeightOfTheTextUnderThatWall()
    {
        double height = Metrics.TextOffset + Metrics.Height - Metrics.BottomOffset;
        double wallY = height + 500 / 304.8;
        var wall = new PairTextPacking.Segment(new(5, wallY), new(15, wallY));
        var result = Evaluate(new PairTextPacking(), [0, 0.1, 0.2, 0.3, 20], Frame, Metrics, [wall]);
        Assert.Equal(3, result.Rows);
        Assert.InRange(GapMm(result), 500, 750);
        Assert.Equal(wall, result.Space.Obstacle);
    }

    [Fact]
    public void TwoRowsOfTwoPointFiveMillimetreTextFitWithin2500Millimetres()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(250 / 304.8) with { TextOffset = 75 / 304.8 };
        double[] references = [0, 900 / 304.8, 950 / 304.8, 4000 / 304.8];
        var result = new PairTextPacking().Evaluate(references, Frame, metrics, [Wall(2500 / 304.8)], [3, 2, 4]);
        Assert.Equal(2, result.Rows);
        Assert.Equal(750, result.Space.GapFt * 304.8, 9);
        Assert.True(result.Space.DepthFt * 304.8 < 2500);
        Assert.InRange(result.Space.HeightFt * 304.8, 328.75, 765.625);
        Assert.Equal(result.Space.DepthFt - result.Space.HeightFt, result.Space.GapFt);
    }

    [Theory]
    [InlineData(250)]
    [InlineData(500)]
    [InlineData(750)]
    public void RaisedTextGapUsesTopOfItsOwnFrame(double gapMm)
    {
        double top = Metrics.TextOffset + Metrics.Height + LabelLayoutConfig.DefaultRowPitch(Metrics.Height);
        var wall = new PairTextPacking.Segment(new(9, top + gapMm / 304.8), new(11, top + gapMm / 304.8));
        var result = Evaluate(new PairTextPacking(), [0, 10, 10.1, 20], Frame, Metrics, [wall]);
        // Стена занимает 2 фута из области длиной 10,35 фута; остальная область свободна.
        // Свободная часть упирается в предел 750 мм.
        double meanGapMm = 750 - (750 - gapMm) * 2 / 10.35;
        Assert.Equal(2, result.Rows);
        Assert.Equal(meanGapMm, GapMm(result), 6);
    }

    [Theory]
    [InlineData(200, -10, 30, -1, 17)]
    [InlineData(-200, -10, 30, 1, 0)]
    [InlineData(200, 15, 20, 1, 0)]
    [InlineData(3500, -10, 30, 1, 0)]
    public void NearestForwardDimLineLimitsOnlyOccupiedTextStrips(double depthMm, double start, double end, double expected, int blocker)
    {
        var dimensionLine = new PairTextPacking.Segment(new(start, depthMm / 304.8), new(end, depthMm / 304.8), 17);
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(2500 / 304.8), dimensionLine]);
        Assert.True(expected > 0 ? GapMm(result) >= 750 : GapMm(result) <= 250);
        Assert.Equal(blocker, result.Space.Obstacle?.DimLineId ?? 0);
    }

    private static PairTextPacking.Result Evaluate(PairTextPacking scorer, IReadOnlyList<double> references, PairTextPacking.Frame frame, LabelMetrics metrics, IReadOnlyList<PairTextPacking.Segment> boundary)
    {
        int segmentCount = references.Count - 1;
        int capacity = Math.Max(0, segmentCount);
        int[] characters = Enumerable.Repeat(3, capacity).ToArray();
        return scorer.Evaluate(references, frame, metrics, boundary, characters);
    }

    private static PairTextPacking.Segment Wall(double y) => new(new(-10, y), new(30, y));

    // Запас за текстом в мм; нет препятствий — +∞.
    private static double GapMm(PairTextPacking.Result result) => result.Space.GapFt * 304.8;
}
