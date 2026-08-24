using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFacePickTests
{
    private const double Gap = 25;

    [Fact]
    public void NearbyGapIsTwentyFiveMillimetres() =>
        Assert.Equal(25, DimensionThresholds.NearbyParallelFaceMm);

    [Fact]
    public void FarFacesStay()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 200, length: 1000),
            Face(id: 2, along: 26, thickness: 50, length: 1000),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void ThinnerWallBeatsThickerWhenNearby()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 200, length: 5000),
            Face(id: 2, along: 25, thickness: 50, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void EqualThicknessKeepsLongerFace()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 200, length: 1000),
            Face(id: 2, along: 8, thickness: 200, length: 3000),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameElementFacesBeyondGapStay()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 20, length: 4000),
            Face(id: 1, along: 26, thickness: 20, length: 4000),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameElementFacesWithinGapCollapse()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 20, length: 4000),
            Face(id: 1, along: 25, thickness: 20, length: 100),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void AdjacentWallJoinCollapses()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 200, length: 4000),
            Face(id: 2, along: 0, thickness: 200, length: 2500),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void GapExactlyAtLimitCulls()
    {
        DimensionFacePick[] faces =
        [
            Face(id: 1, along: 0, thickness: 200, length: 100),
            Face(id: 2, along: 25, thickness: 50, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    private static DimensionFacePick Face(long id, double along, double thickness, double length) =>
        new(id, thickness, length, along);
}
