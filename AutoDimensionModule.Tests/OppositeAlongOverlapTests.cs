using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OppositeAlongOverlapTests
{
    [Theory]
    [InlineData(0, 5000, 0, 5000, true)]
    [InlineData(0, 5000, 0, 4000, true)]
    [InlineData(0, 5000, 1000, 6000, true)]
    [InlineData(0, 5000, 1000, 6001, false)]
    [InlineData(0, 5000, 0, 3999, false)]
    [InlineData(0, 5000, 1000, 2000, false)]
    [InlineData(0, 1000, 1000, 2000, false)]
    [InlineData(0, 1000, 1001, 2000, false)]
    [InlineData(-500, 500, 0, 1000, true)]
    public void EndsStayWithinToleranceAndProjectionsCross(
        double aMin,
        double aMax,
        double bMin,
        double bMax,
        bool expected)
    {
        bool actual = DimensionThresholds.OverlapsAlongMm(aMin, aMax, bMin, bMax);
        Assert.Equal(expected, actual);
    }
}
