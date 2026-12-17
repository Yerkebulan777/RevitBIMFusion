using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class MeanDepthProfileTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SlopedDepthIsClampedAtBothLimitsBeforeAveraging(bool reverse)
    {
        var span = new MeanDepthProfile.Span(0, 4, reverse ? 3 : -1, reverse ? -1 : 3);

        var result = MeanDepthProfile.MeasureMeanDepth([span], 0, 4, 1, 1);

        Assert.Equal(0.625, result.Depth, 9);
    }

    [Fact]
    public void OpenProbesHaveFiniteWeightWithoutRetainingOldObstacles()
    {
        MeanDepthProfile.Span span = new(4, 6, 1, 1);

        Assert.Equal(4.2, MeanDepthProfile.MeasureMeanDepth([span, span], 0, 10, 5, 1).Depth, 9);
        Assert.Equal(double.PositiveInfinity, MeanDepthProfile.MeasureMeanDepth([], 0, 10, 5, 1).Depth);
        Assert.Equal(double.PositiveInfinity, MeanDepthProfile.MeasureMeanDepth([span], 0, 0, 5, 1).Depth);
        Assert.Equal(1, MeanDepthProfile.MeasureMeanDepth([span], 4, 6, 5, 1).Depth, 9);
    }

    [Theory]
    [InlineData(0, 150, 150, (150 + 3000 + 3000) / 3.0)] // Obstacle on left edge
    [InlineData(175, 325, 100, (3000 + 100 + 3000) / 3.0)] // Obstacle at center midpoint
    [InlineData(350, 500, 200, (3000 + 3000 + 200) / 3.0)] // Obstacle on right edge
    public void ShortLineWithOffCenterObstacleCatchesObstacleViaAdaptiveProbes(
        double obsMin, double obsMax, double obsDepth, double expectedDepth)
    {
        // 500 mm line with probeStep = 1000 mm.
        // With a single midpoint probe (t=0.5, 250 mm), edge obstacles would be missed completely,
        // resulting in Depth = PositiveInfinity.
        // With MinAlongDepthProbeCount = 3, probes are placed at ~83.3, 250, 416.7 mm,
        // reliably detecting obstacles near edges and center.
        MeanDepthProfile.Span obstacle = new(obsMin, obsMax, obsDepth, obsDepth);

        double depth = MeanDepthProfile.MeasureMeanDepth([obstacle], 0, 500, 3000, 1000).Depth;

        Assert.Equal(expectedDepth, depth, 9);
    }

    [Fact]
    public void ProbeAlongSafeWhenCountIsNonPositive()
    {
        Assert.Equal(5, MeanDepthProfile.ProbeAlong(0, 10, 0, 0));
        Assert.Equal(5, MeanDepthProfile.ProbeAlong(0, 10, -3, 0));
    }
}
