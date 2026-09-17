using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFaceReachTests
{
    [Fact]
    public void ReachFactorIsOneAndAHalf() =>
        Assert.Equal(1.5, DimensionThresholds.FaceOffsetReachFactor);

    [Fact]
    public void FaceOnOffsetStays() =>
        Assert.True(DimensionThresholds.FaceIsWithinOffsetReach(1000, 1000));

    [Fact]
    public void FaceAtExactReachStays() =>
        Assert.True(DimensionThresholds.FaceIsWithinOffsetReach(1500, 1000));

    [Fact]
    public void FaceBeyondReachDrops() =>
        Assert.False(DimensionThresholds.FaceIsWithinOffsetReach(1501, 1000));

    [Fact]
    public void ShortRoomOffsetScalesReach() =>
        Assert.True(DimensionThresholds.FaceIsWithinOffsetReach(375, 250));
}
