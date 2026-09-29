using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFaceClipTests
{
    [Fact]
    public void LongCrossingFaceHitsWhenLineCrossesNearEnd()
    {
        // 20 ед. поперечной грани, линия в 1 ед. от торца: центр на расстоянии 9, пересечение — 0.
        Assert.Equal(0, DimensionFaceClip.DistanceToClip(-1, 19));
        Assert.False(DimensionThresholds.FaceIsWithinOffsetReach(9, 1));
        Assert.True(DimensionFaceClip.Hits(
            alongMin: 5,
            alongMax: 5.2,
            signedPerpMin: -1,
            signedPerpMax: 19,
            clipLength: 10,
            offset: 1));
    }

    [Fact]
    public void AlongWallEndFaceHitsAtOffset() =>
        Assert.True(DimensionFaceClip.Hits(
            alongMin: 10,
            alongMax: 10,
            signedPerpMin: 0.9,
            signedPerpMax: 1.1,
            clipLength: 10,
            offset: 1));

    [Fact]
    public void FaceBeyondReachDrops() =>
        Assert.False(DimensionFaceClip.Hits(
            alongMin: 5,
            alongMax: 5.2,
            signedPerpMin: 3.1,
            signedPerpMax: 12,
            clipLength: 10,
            offset: 1));

    [Fact]
    public void FaceOutsideClipAlongDrops() =>
        Assert.False(DimensionFaceClip.Hits(
            alongMin: -2,
            alongMax: -1,
            signedPerpMin: -1,
            signedPerpMax: 1,
            clipLength: 10,
            offset: 1));

    [Fact]
    public void FaceOverlappingClipStartHits() =>
        Assert.True(DimensionFaceClip.Hits(
            alongMin: -0.05,
            alongMax: 0.1,
            signedPerpMin: 0,
            signedPerpMax: 0,
            clipLength: 10,
            offset: 1));

    [Fact]
    public void EntirelyNegativePerpUsesNearEdge() =>
        Assert.Equal(1, DimensionFaceClip.DistanceToClip(-5, -1));

    [Fact]
    public void AlongForPickUsesOverlapMidpoint() =>
        Assert.Equal(5.1, DimensionFaceClip.AlongForPick(5, 5.2, 10), 6);
}
