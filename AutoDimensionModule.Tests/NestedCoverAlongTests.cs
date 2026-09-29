using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class NestedCoverAlongTests
{
    [Theory]
    [InlineData(0, 1000, 0, 1000, true)]
    [InlineData(0, 1000, 100, 900, true)]
    [InlineData(0, 900, 300, 1000, true)]
    [InlineData(300, 1000, 0, 900, false)]
    [InlineData(0, 1000, -200, 800, true)]
    [InlineData(0, 1000, -501, 600, false)]
    [InlineData(0, 1000, 200, 1200, true)]
    [InlineData(0, 1000, 200, 1501, false)]
    [InlineData(0, 1000, 1500, 2000, false)]
    [InlineData(0, 1000, 1100, 1200, false)]
    [InlineData(0, 1000, 1000, 1200, false)]
    [InlineData(1000, 2000, 0, 1000, false)]
    [InlineData(0, 200, -50, 250, false)]
    [InlineData(0, 1000, 100, 1100, true)]
    [InlineData(0, 1000, 501, 1501, false)]
    public void ValidatesCoverWithTolerance(
        double coverMin,
        double coverMax,
        double innerMin,
        double innerMax,
        bool expected)
    {
        bool actual = DimensionThresholds.IsInsideCoverAlongMm(coverMin, coverMax, innerMin, innerMax);
        Assert.Equal(expected, actual);
    }
}
