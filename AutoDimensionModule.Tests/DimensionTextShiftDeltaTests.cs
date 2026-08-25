using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextShiftDeltaTests
{
    [Theory]
    [InlineData(0, 4)]
    [InlineData(3, 4)]
    [InlineData(0, 1)]
    public void EndSegmentsDropAwayFromReferencesShift(int segmentIndex, int segmentCount)
    {
        Assert.False(DimensionTextShiftDelta.IncludeAwayFromReferences(segmentIndex, segmentCount));
    }

    [Fact]
    public void InnerSegmentKeepsAwayFromReferencesShift()
    {
        Assert.True(DimensionTextShiftDelta.IncludeAwayFromReferences(segmentIndex: 1, segmentCount: 4));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(3, 4)]
    [InlineData(0, 1)]
    public void EndSegmentsKeepAlongShiftWhenMovingAwayFromReferences(int segmentIndex, int segmentCount)
    {
        Assert.True(DimensionTextShiftDelta.IncludeAlong(segmentIndex, segmentCount, hasAwayFromReferences: true));
    }

    [Fact]
    public void InnerSegmentDropsAlongShiftWhenMovingAwayFromReferences()
    {
        Assert.False(DimensionTextShiftDelta.IncludeAlong(segmentIndex: 1, segmentCount: 4, hasAwayFromReferences: true));
    }

    [Fact]
    public void InnerSegmentKeepsAlongShiftWhenAwayFromReferencesIsUnknown()
    {
        Assert.True(DimensionTextShiftDelta.IncludeAlong(segmentIndex: 1, segmentCount: 4, hasAwayFromReferences: false));
    }
}
