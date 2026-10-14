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
        Assert.Equal(1, result.WallBuffer);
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
        Assert.Equal(0, result.WallBuffer);
    }

    [Theory]
    [InlineData(250, -1)]
    [InlineData(375, -0.5)]
    [InlineData(500, 0)]
    [InlineData(750, 1)]
    public void WallBonusUsesGapAfterTextStack(double gapMm, double expected)
    {
        double y = Metrics.TextOffset + LabelLayoutConfig.DefaultRowPitch(Metrics.Height) + gapMm / 304.8;
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(y)]);
        Assert.Equal(expected, result.WallBuffer, 9);
    }

    [Fact]
    public void EndWallsOutsideTextStripDoNotBlock()
    {
        PairTextPacking.Segment[] ends = [new(new(0, 0), new(0, 10)), new(new(10, 0), new(10, 10))];
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, ends);
        Assert.Equal(1, result.WallBuffer);
    }

    [Fact]
    public void CrossingWallInTextStripHasZeroClearance()
    {
        var crossing = new PairTextPacking.Segment(new(5, -1), new(5, 1));
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [crossing]);
        Assert.Equal(-1, result.WallBuffer);
    }

    [Fact]
    public void BackSideWallDoesNotLimitBuffer()
    {
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(-650 / 304.8)]);
        Assert.Equal(1, result.WallBuffer);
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
        double y = 8 + Metrics.TextOffset + LabelLayoutConfig.DefaultRowPitch(Metrics.Height) + 500 / 304.8;
        LabelPoint start = along * -10 + normal * y;
        LabelPoint end = along * 30 + normal * y;
        var wall = new PairTextPacking.Segment(start, end);
        var result = Evaluate(new PairTextPacking(), [0, 10, 20], frame, Metrics, [wall]);
        Assert.Equal(1, result.DensityRows);
        Assert.Equal(0, result.WallBuffer, 9);
    }

    [Fact]
    public void ReusingBuffersDoesNotRetainOldRowsOrSpan()
    {
        var scorer = new PairTextPacking();
        Evaluate(scorer, [.. Enumerable.Range(0, 10).Select(i => i * 0.001)], Frame, Metrics, []);
        var result = Evaluate(scorer, [0, 10], Frame, Metrics, [new(new(15, 0), new(15, 1))]);
        Assert.Equal(1, result.Rows);
        Assert.Equal(1, result.WallBuffer);
    }

    [Fact]
    public void NewFactorsAreAdditiveAndVisibleInPairLog()
    {
        var pair = DimPairScore.Of(0, rooms: 1, shift: 1, weight: 1) with { DensityRows = 0.5, WallBuffer = 0.25 };
        Assert.Equal(4.75, pair.Total);
        Assert.Contains("t0.5 f0.25", pair.Factors());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void RowBonusDecreasesLinearly(int rows)
    {
        int referenceCount = rows + 1;
        double[] refs = [.. Enumerable.Range(0, referenceCount).Select(i => i * 0.01)];
        var result = Evaluate(new PairTextPacking(), refs, Frame, Metrics, []);
        Assert.Equal(rows, result.Rows);
        double expected = rows >= 4 ? -1 : 1 - (rows - 1) / 2d;
        Assert.Equal(expected, result.DensityRows, 9);
    }

    [Fact]
    public void ClippingIgnoresWallCrossingOutsideTextStrip()
    {
        var wall = new PairTextPacking.Segment(new(0, -1), new(10, 10));
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [wall]);
        Assert.Equal(1, result.WallBuffer);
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
            double y = Metrics.TextOffset + LabelLayoutConfig.DefaultRowPitch(Metrics.Height);
            var result = Evaluate(new PairTextPacking(), [0, 10], Frame, Metrics, [Wall(y)]);
            Assert.Equal(-1, result.WallBuffer);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = oldMin;
            DimensionThresholds.PairWallBufferMaxMm = oldMax;
        }
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(5, 2)]
    public void FormattedValueControlsRowCount(int characters, int expectedRows)
    {
        double length = 800 / 304.8;
        double glyphHeight = 250 / 304.8;
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(glyphHeight);
        double end = 2 * length;
        var result = new PairTextPacking().Evaluate([0, length, end], Frame, metrics, [], [characters, characters]);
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
        var shortText = scorer.Evaluate([0, length], Frame, metrics, [wall], [3]);
        var formattedText = scorer.Evaluate([0, length], Frame, metrics, [wall], [5]);
        Assert.Equal(1, shortText.WallBuffer);
        Assert.Equal(-1, formattedText.WallBuffer);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5.5, -1)]
    public void PartitionOnlyBlocksWhenItCrossesText(double along, double expected)
    {
        var partition = new PairTextPacking.Segment(new(along, -1), new(along, 1));
        var result = Evaluate(new PairTextPacking(), [0, 1, 10], Frame, Metrics, [partition]);
        Assert.Equal(expected, result.WallBuffer);
    }

    [Fact]
    public void AlongPitchDoesNotExpandWallStrip()
    {
        var wall = new PairTextPacking.Segment(new(0.67, -1), new(0.67, 1));
        var result = Evaluate(new PairTextPacking(), [0, 1], Frame, Metrics, [wall]);
        Assert.Equal(1, result.WallBuffer);
    }

    [Fact]
    public void ReusingBuffersDoesNotRetainOldTextStrips()
    {
        var scorer = new PairTextPacking();
        Evaluate(scorer, [0, 1, 10], Frame, Metrics, []);
        var result = Evaluate(scorer, [0, 10], Frame, Metrics, [new(new(0.5, -1), new(0.5, 1))]);
        Assert.Equal(1, result.WallBuffer);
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
        double wallY = expectedOffset + 0.15 + 500 / 304.8;
        var result = Evaluate(new PairTextPacking(), [0, 10], Frame, metrics, [Wall(wallY)]);
        Assert.Equal(0, result.WallBuffer, 9);
    }

    [Fact]
    public void PackedChainCanCheckSeveralRoomBoundaries()
    {
        var scorer = new PairTextPacking();
        var packing = scorer.Evaluate([0, 1, 10], Frame, Metrics, [], [3, 3]);
        var partition = new PairTextPacking.Segment(new(1, -1), new(1, 10));
        double openRoom = scorer.WallBuffer(Frame, Metrics, [partition, Wall(-0.5)], packing.Rows);
        double wallY = 0.18 + 500 / 304.8;
        double limitedRoom = scorer.WallBuffer(Frame, Metrics, [partition, Wall(wallY)], packing.Rows);
        Assert.Equal(1, packing.Rows);
        Assert.Equal(1, packing.DensityRows);
        Assert.Equal(1, openRoom);
        Assert.Equal(0, limitedRoom, 9);
    }

    [Fact]
    public void InvalidFrameClearsPreviousPacking()
    {
        var scorer = new PairTextPacking();
        _ = scorer.Evaluate([0, 10], Frame, Metrics, [], [3]);
        var invalid = new PairTextPacking.Frame(default, Frame.Normal, 0);
        var packing = scorer.Evaluate([0, 10], invalid, Metrics, [], [3]);
        Assert.Equal(default, packing);
        Assert.Equal(0, scorer.WallBuffer(Frame, Metrics, [], packing.Rows));
    }

    private static PairTextPacking.Result Evaluate(PairTextPacking scorer, IReadOnlyList<double> references, PairTextPacking.Frame frame, LabelMetrics metrics, IReadOnlyList<PairTextPacking.Segment> boundary)
    {
        int segmentCount = references.Count - 1;
        int capacity = Math.Max(0, segmentCount);
        int[] characters = Enumerable.Repeat(3, capacity).ToArray();
        return scorer.Evaluate(references, frame, metrics, boundary, characters);
    }

    private static PairTextPacking.Segment Wall(double y) => new(new(-10, y), new(30, y));
}
