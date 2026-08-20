using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class MergePerpGapTests
{
    [Theory]
    [InlineData(0, 300.0)]
    [InlineData(1000.0, 300.0)]
    [InlineData(3000.0, 300.0)]
    [InlineData(3000.1, 500.0)]
    [InlineData(5000.0, 500.0)]
    [InlineData(5000.1, 1000.0)]
    [InlineData(10_000.0, 1000.0)]
    [InlineData(20_000.0, 1000.0)]
    public void UsesLengthSteps(double averageLengthMm, double expected) =>
        Assert.Equal(expected, DimensionThresholds.ResolveMergePerpGapMm(averageLengthMm));
}
