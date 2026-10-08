using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomOffsetTests
{
    [Theory]
    [InlineData(4.9, 6000, 0)]
    [InlineData(5, 1600, 0)]
    [InlineData(5.1, 1500, 0)]
    [InlineData(5.1, 1501, 50)]
    [InlineData(10, 4000, 50)]
    [InlineData(10.1, 3000, 50)]
    [InlineData(10.1, 3001, 100)]
    [InlineData(15, 6000, 100)]
    [InlineData(15.1, 5000, 100)]
    [InlineData(15.1, 5001, 150)]
    [InlineData(20, int.MaxValue, 0)]
    public void GapCorrectionTakesHighestTierWhenAreaAndGapBothExceed(double areaM2, int wallGapMm, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(areaM2, wallGapMm));
    }

    [Theory]
    [InlineData(999, -100)]
    [InlineData(1000, 0)]
    [InlineData(1500, 0)]
    public void ShortLineShiftsLessOnlyBelowThreshold(double lengthMm, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetShortLineMm(lengthMm));
    }

    [Fact]
    public void BaseOffsetDependsOnlyOnSide()
    {
        Assert.Equal(500, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: 1, inwardNormalY: 0));
        Assert.Equal(500, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: 0, inwardNormalY: -1));
        Assert.Equal(250, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: -1, inwardNormalY: 0));
    }
}
