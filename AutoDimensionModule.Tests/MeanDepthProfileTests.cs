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
        var span = new MeanDepthProfile.Span(0, 4, reverse ? 3 : -1, reverse ? -1 : 3, 7);

        var result = MeanDepthProfile.MeasureMeanDepth([span], 0, 4, 1, 1);

        Assert.Equal(0.625, result.Depth, 9);
        Assert.Equal(7, result.Obstacle);
    }

    [Fact]
    public void OpenProbesHaveFiniteWeightWithoutRetainingOldObstacles()
    {
        MeanDepthProfile.Span span = new(4, 6, 1, 1, 7);

        Assert.Equal(4.2, MeanDepthProfile.MeasureMeanDepth([span, span], 0, 10, 5, 1).Depth, 9);
        Assert.Equal(new(double.PositiveInfinity, -1), MeanDepthProfile.MeasureMeanDepth([], 0, 10, 5, 1));
        Assert.Equal(new(double.PositiveInfinity, -1), MeanDepthProfile.MeasureMeanDepth([span], 0, 0, 5, 1));
        Assert.Equal(1, MeanDepthProfile.MeasureMeanDepth([span], 4, 6, 5, 1).Depth, 9);
    }

    [Theory]
    [InlineData(0, 150, 99, 150, (150 + 3000 + 3000) / 3.0)] // Obstacle on left edge
    [InlineData(175, 325, 55, 100, (3000 + 100 + 3000) / 3.0)] // Obstacle at center midpoint
    [InlineData(350, 500, 42, 200, (3000 + 3000 + 200) / 3.0)] // Obstacle on right edge
    public void ShortLineWithOffCenterObstacleCatchesObstacleViaAdaptiveProbes(
        double obsMin, double obsMax, int obstacleId, double obsDepth, double expectedDepth)
    {
        // 500 mm line with probeStep = 1000 mm.
        // With a single midpoint probe (t=0.5, 250 mm), edge obstacles would be missed completely,
        // resulting in Depth = PositiveInfinity and Obstacle = -1.
        // With MinAlongDepthProbeCount = 3, probes are placed at ~83.3, 250, 416.7 mm,
        // reliably detecting obstacles near edges and center.
        MeanDepthProfile.Span obstacle = new(obsMin, obsMax, obsDepth, obsDepth, obstacleId);

        var result = MeanDepthProfile.MeasureMeanDepth([obstacle], 0, 500, 3000, 1000);

        Assert.Equal(obstacleId, result.Obstacle);
        Assert.Equal(expectedDepth, result.Depth, 9);
    }

    [Fact]
    public void NearestDepthCatchesNarrowObstacleTheMeanWashesOut()
    {
        // 7300 mm line, a 400 mm shaft 1000 mm ahead between the 1000 mm probes, a sloped wall reaching 2000 mm at its clipped end.
        MeanDepthProfile.Span shaft = new(4100, 4500, 1000, 1000, 1);
        MeanDepthProfile.Span sloped = new(-1000, 2000, 5000, 2000, 2);

        Assert.True(MeanDepthProfile.MeasureMeanDepth([shaft, sloped], 0, 7300, 10_000, 1000).Depth > 1500);
        Assert.Equal(1000, MeanDepthProfile.MeasureNearestDepth([shaft, sloped], 0, 7300).Depth, 9);
        Assert.Equal(1, MeanDepthProfile.MeasureNearestDepth([shaft, sloped], 0, 7300).Obstacle);
        Assert.Equal(2000, MeanDepthProfile.MeasureNearestDepth([shaft, sloped], 0, 4000).Depth, 9);
        Assert.Equal(double.PositiveInfinity, MeanDepthProfile.MeasureNearestDepth([], 0, 7300).Depth);
    }

    [Fact]
    public void ProbeAlongSafeWhenCountIsNonPositive()
    {
        Assert.Equal(5, MeanDepthProfile.ProbeAlong(0, 10, 0, 0));
        Assert.Equal(5, MeanDepthProfile.ProbeAlong(0, 10, -3, 0));
    }
}
