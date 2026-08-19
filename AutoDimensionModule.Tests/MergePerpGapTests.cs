using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class MergePerpGapTests
{
    [Fact]
    public void ShortPairStaysOnFlatFloor() =>
        Assert.Equal(
            300.0,
            DimensionThresholds.ResolveMergePerpGapMm(1000.0));

    [Fact]
    public void CrossoverAtSixMeters() =>
        Assert.Equal(
            300.0,
            DimensionThresholds.ResolveMergePerpGapMm(6000.0));

    [Fact]
    public void LongPairScalesWithLongestLine() =>
        Assert.Equal(
            500.0,
            DimensionThresholds.ResolveMergePerpGapMm(10_000.0));
}
