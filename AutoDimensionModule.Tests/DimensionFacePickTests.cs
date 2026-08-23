using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFacePickTests
{
    private const double Gap = 10;

    [Fact]
    public void NearbyGapIsTenMillimetres() =>
        Assert.Equal(10, DimensionThresholds.NearbyParallelFaceMm);

    [Fact]
    public void FarFacesStay()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 200, length: 1000),
            Wall(id: 2, along: 11, thickness: 50, length: 1000),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void WallBeatsNearbyColumn()
    {
        DimensionFacePick[] faces =
        [
            Column(id: 10, along: 0, length: 400),
            Wall(id: 1, along: 8, thickness: 200, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void ThinnerWallBeatsThickerWhenNearby()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 200, length: 5000),
            Wall(id: 2, along: 10, thickness: 50, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void EqualThicknessKeepsLongerFace()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 200, length: 1000),
            Wall(id: 2, along: 8, thickness: 200, length: 3000),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameElementFacesBeyondGapStay()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 20, length: 4000),
            Wall(id: 1, along: 20, thickness: 20, length: 4000),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameElementFacesWithinGapCollapse()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 20, length: 4000),
            Wall(id: 1, along: 10, thickness: 20, length: 100),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void AdjacentWallJoinCollapses()
    {
        DimensionFacePick[] faces =
        [
            Wall(id: 1, along: 0, thickness: 200, length: 4000),
            Wall(id: 2, along: 0, thickness: 200, length: 2500),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void GapExactlyAtLimitCulls()
    {
        DimensionFacePick[] faces =
        [
            Column(id: 10, along: 0, length: 400),
            Wall(id: 1, along: 10, thickness: 200, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void ChainDropsColumnsAgainstWall()
    {
        DimensionFacePick[] faces =
        [
            Column(id: 10, along: 0, length: 400),
            Wall(id: 1, along: 8, thickness: 200, length: 2000),
            Column(id: 11, along: 16, length: 400),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    private static DimensionFacePick Wall(long id, double along, double thickness, double length) =>
        new(id, IsWall: true, thickness, length, along);

    private static DimensionFacePick Column(long id, double along, double length) =>
        new(id, IsWall: false, Thickness: 0, length, along);
}
