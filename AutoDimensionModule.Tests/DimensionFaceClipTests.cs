using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFaceClipTests
{
    [Fact]
    public void LongCrossingFaceHitsWhenLineCrossesNearEnd()
    {
        // 20 ед. поперечной грани, линия в 1 ед. от торца: центр далеко, пересечение — 0.
        Assert.Equal(0, DimensionFaceClip.DistanceToClip(-1, 19));
        Assert.True(DimensionFaceClip.Hits(
            alongMin: 5,
            alongMax: 5.2,
            signedPerpMin: -1,
            signedPerpMax: 19,
            clipLength: 10));
    }

    [Fact]
    public void AlongWallEndFaceHitsWithinThreeMetres() =>
        Assert.True(DimensionFaceClip.Hits(
            alongMin: 10,
            alongMax: 10,
            signedPerpMin: UnitManager.MmToFoot(2900),
            signedPerpMax: UnitManager.MmToFoot(3100),
            clipLength: 10));

    [Fact]
    public void FaceBeyondThreeMetresDrops() =>
        Assert.False(DimensionFaceClip.Hits(
            alongMin: 5,
            alongMax: 5.2,
            signedPerpMin: UnitManager.MmToFoot(3001),
            signedPerpMax: UnitManager.MmToFoot(4000),
            clipLength: 10));

    [Fact]
    public void FaceOutsideClipAlongDrops() =>
        Assert.False(DimensionFaceClip.Hits(
            alongMin: -2,
            alongMax: -1,
            signedPerpMin: -1,
            signedPerpMax: 1,
            clipLength: 10));

    [Fact]
    public void FaceOverlappingClipStartHits() =>
        Assert.True(DimensionFaceClip.Hits(
            alongMin: -0.05,
            alongMax: 0.1,
            signedPerpMin: 0,
            signedPerpMax: 0,
            clipLength: 10));

    [Fact]
    public void EntirelyNegativePerpUsesNearEdge() =>
        Assert.Equal(1, DimensionFaceClip.DistanceToClip(-5, -1));

    [Fact]
    public void AlongForPickUsesOverlapMidpoint() =>
        Assert.Equal(5.1, DimensionFaceClip.AlongForPick(5, 5.2, 10), 6);
}
