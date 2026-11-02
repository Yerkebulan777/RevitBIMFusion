using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class PairTextMeanDepthTests
{
    private static readonly LabelMetrics Metrics = new(0.1, 0.3) { GlyphLift = 0.03 };
    private static readonly PairTextPacking.Frame Frame = new(new(1, 0), new(0, 1), 0);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShortProtrusionAtProbeLimitsThatProbe(bool reverse)
    {
        PairTextPacking.Segment near = new(new(4.985, 0.5), new(5.015, 0.5));
        PairTextPacking.Segment far = new(new(0, 2), new(10, 2));
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, reverse ? [far, near, near] : [near, far], [3]);

        Assert.Equal(0.5, result.Space.DepthFt, 9);
        Assert.Equal(0.5 - Metrics.GlyphLift - Metrics.Height, result.Space.GapFt, 9);
    }

    [Fact]
    public void SlopedBoundaryUsesMeanDepthInsteadOfNearestEndpoint()
    {
        var slope = new PairTextPacking.Segment(new(4.85, 0.5), new(5.15, 0.5003));
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [slope], [3]);

        Assert.Equal(0.50015, result.Space.DepthFt, 9);
    }

    [Fact]
    public void CrossingBoundariesUseNearestDepthAtProbe()
    {
        PairTextPacking.Segment[] boundary = [new(new(4.85, 0.5), new(5.15, 0.5003)), new(new(4.85, 0.5003), new(5.15, 0.5))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, boundary, [3]);

        Assert.Equal(0.50015, result.Space.DepthFt, 9);
    }

    [Fact]
    public void GapBetweenTextsParticipatesWithoutIncludingEmptyEnds()
    {
        PairTextPacking.Segment[] boundary = [new(new(0, 2), new(20, 2)), new(new(9.985, 0.5), new(10.015, 0.5))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10, 20], Frame, Metrics, boundary, [3, 3]);

        Assert.Equal(2, result.Space.DepthFt, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(135)]
    public void RotatedProtrusionKeepsTheSameMean(double degrees)
    {
        double angle = degrees * Math.PI / 180;
        var along = new LabelPoint(Math.Cos(angle), Math.Sin(angle));
        LabelPoint normal = along.Perp;
        LabelPoint Point(double x, double y) => along * x + normal * (y + 8);
        var frame = new PairTextPacking.Frame(along, normal, 8);
        PairTextPacking.Segment[] boundary = [new(Point(4.985, 0.5), Point(5.015, 0.5)), new(Point(0, 2), Point(10, 2))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], frame, Metrics, boundary, [3]);

        Assert.Equal(0.5, result.Space.DepthFt, 9);
    }

    [Fact]
    public void OpenPartHasFiniteContributionBesideAnObstacle()
    {
        var near = new PairTextPacking.Segment(new(4.985, 0.5), new(5.015, 0.5));
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [near], [3]);
        Assert.Equal(0.5, result.Space.DepthFt, 9);
        Assert.True(GapMm(result) < 750);
    }

    [Fact]
    public void FarBoundariesBehindNearWallDoNotChangeMean()
    {
        PairTextPacking.Segment[] boundary = [new(new(0, 0.5), new(10, 0.5)),
            .. Enumerable.Range(0, 200).Select(i => new PairTextPacking.Segment(new(4.85 + i * 0.001, 2), new(4.95 + i * 0.001, 2)))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, boundary, [3]);

        Assert.Equal(0.5, result.Space.DepthFt, 9);
    }

    [Fact]
    public void AddingDistantWallCannotImproveProtrusionScore()
    {
        var near = new PairTextPacking.Segment(new(4.9, 0.5), new(5.1, 0.5));
        var far = new PairTextPacking.Segment(new(0, 10), new(10, 10));
        var open = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [near], [3]);
        var enclosed = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [near, far], [3]);

        Assert.Equal(open.Space.GapFt, enclosed.Space.GapFt, 9);
        Assert.Equal(open.Space.DepthFt, enclosed.Space.DepthFt, 9);
    }

    [Theory]
    [InlineData(-0.05)]
    [InlineData(0.0000573)]
    [InlineData(0.05)]
    public void AlmostPerpendicularPartitionDoesNotLimitDepth(double tiltDegrees)
    {
        double drift = Math.Tan(tiltDegrees * Math.PI / 180);
        var partition = new PairTextPacking.Segment(new(5 - drift, -1), new(5 + drift, 1));
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [partition], [3]);

        Assert.True(double.IsPositiveInfinity(result.Space.DepthFt));
        Assert.Null(result.Space.Obstacle);
    }

    [Fact]
    public void OutwardSearchCannotUseExcessDepthToHideBlockedNeighbor()
    {
        PairTextPacking.Segment[] boundary = [new(new(-100, 10), new(100, 10)),
            new(new(-0.375, 2.6), new(2.4125, 2.6)), new(new(2.4125, 0.5), new(100, 0.5))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 0.1, 10], Frame, Metrics, boundary, [3, 3]);
        double height = Metrics.GlyphLift + Metrics.Height;
        double expectedGapMm = (750 + (0.5 - height) * 304.8) / 2;

        Assert.Equal(expectedGapMm, GapMm(result), 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlopedDepthSaturatesBeforeAveraging(bool reverse)
    {
        double limit = Metrics.GlyphLift + Metrics.Height + 750 / 304.8;
        var slope = new PairTextPacking.Segment(new(4.85, limit - 0.0002), new(5.15, limit + 0.0002));
        if (reverse)
        {
            slope = slope with { Start = slope.End, End = slope.Start };
        }

        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [slope], [3]);
        Assert.Equal(limit, result.Space.DepthFt, 9);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.1, true)]
    public void EqualZeroThresholdsStillDistinguishPositiveClearance(double gap, bool clear)
    {
        double oldMin = DimensionThresholds.PairWallBufferMinMm;
        double oldMax = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMinMm = 0;
            DimensionThresholds.PairWallBufferMaxMm = 0;
            double y = Metrics.GlyphLift + Metrics.Height + gap;
            var wall = new PairTextPacking.Segment(new(0, y), new(10, y));
            var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [wall], [3]);

            Assert.Equal(clear, result.Space.GapFt > 0);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = oldMin;
            DimensionThresholds.PairWallBufferMaxMm = oldMax;
        }
    }

    [Fact]
    public void LaterOutwardSlotWithBetterMeanIsUsed()
    {
        PairTextPacking.Segment[] boundary = [new(new(-100, 10), new(100, 10)),
            new(new(-0.375, 2), new(2.4125, 2)), new(new(2.4125, 0.5), new(100, 0.5))];
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 0.1, 10], Frame, Metrics, boundary, [3, 3]);
        double height = Metrics.GlyphLift + Metrics.Height;
        double expectedGapMm = (1.25 - height) * 304.8;

        Assert.Equal(expectedGapMm, GapMm(result), 6);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 17)]
    [InlineData(true, 0)]
    [InlineData(true, 17)]
    public void DepthUsesOnlyParallelWallsAndDimensionLines(bool perpendicular, int dimensionId)
    {
        PairTextPacking.Segment far = new(new(0, 2), new(10, 2));
        PairTextPacking.Segment other = perpendicular
            ? new(new(5, -1), new(5, 1), dimensionId)
            : new(new(4.85, 0.1), new(5.15, 0.2), dimensionId);
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [far, other], [3]);

        Assert.Equal(2, result.Space.DepthFt, 9);
        Assert.Equal(far, result.Space.Obstacle);
    }

    [Theory]
    [InlineData(0.05, true)]
    [InlineData(0.2, false)]
    [InlineData(179.95, true)]
    [InlineData(179.8, false)]
    public void TextDepthUsesTheSameParallelAngleTolerance(double degrees, bool included)
    {
        double angle = degrees * Math.PI / 180;
        var start = new LabelPoint(Math.Cos(angle) > 0 ? 4.8 : 5.2, 1);
        var end = new LabelPoint(start.X + 0.4 * Math.Cos(angle), start.Y + 0.4 * Math.Sin(angle));
        PairTextPacking.Segment far = new(new(0, 2), new(10, 2));
        var result = new PairTextPacking().EvaluateAvailableSpace([0, 10], Frame, Metrics, [far, new(start, end)], [3]);

        if (included)
        {
            Assert.InRange(result.Space.DepthFt, 0.9, 1.1);
        }
        else
        {
            Assert.Equal(2, result.Space.DepthFt, 9);
        }
    }

    private static double GapMm(PairTextPacking.Result result) => result.Space.GapFt * 304.8;
}
