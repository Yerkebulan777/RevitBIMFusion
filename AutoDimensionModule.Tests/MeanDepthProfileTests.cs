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

        var result = new MeanDepthProfile().MeasureMeanDepth([span], 0, 4, 1);

        Assert.Equal(0.625, result.Depth, 9);
        Assert.Equal(7, result.Obstacle);
    }

    [Fact]
    public void OpenAreasHaveFiniteWeightAndBuffersDoNotRetainOldObstacles()
    {
        var profile = new MeanDepthProfile();
        MeanDepthProfile.Span span = new(4, 6, 1, 1, 7);

        Assert.Equal(4.2, profile.MeasureMeanDepth([span, span], 0, 10, 5).Depth, 9);
        Assert.Equal(new(double.PositiveInfinity, -1), profile.MeasureMeanDepth([], 0, 10, 5));
        Assert.Equal(new(double.PositiveInfinity, -1), profile.MeasureMeanDepth([span], 0, 0, 5));
        Assert.Equal(1, profile.MeasureMeanDepth([span], 4, 6, 5).Depth, 9);
    }
}
