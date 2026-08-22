using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class OutsideIntervalMergeTests
{
    [Fact]
    public void EmptyIntervalsCountAsFullInteriorGap()
    {
        Assert.True(OutsideIntervalMerge.HasLargeInteriorGap([], length: 10, gapThreshold: 1));
    }

    [Fact]
    public void FullCoverageHasNoLargeGap()
    {
        Assert.False(OutsideIntervalMerge.HasLargeInteriorGap([(0, 10)], length: 10, gapThreshold: 1));
    }

    [Fact]
    public void InteriorGapAboveThresholdIsLarge()
    {
        Assert.True(OutsideIntervalMerge.HasLargeInteriorGap([(0, 2), (5, 10)], length: 10, gapThreshold: 1));
    }
}
