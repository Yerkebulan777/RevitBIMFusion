using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFacePickTests
{
    private const double Gap = 25;

    [Fact]
    public void FarFacesStay()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 1000),
            Face(along: 26, thickness: 50, length: 1000),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void ThinnerWallBeatsThickerWhenNearby()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 5000),
            Face(along: 25, thickness: 50, length: 100),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void EqualThicknessKeepsLongerFace()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 1000),
            Face(along: 8, thickness: 200, length: 3000),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void NearbyEqualFacesWithinGapKeepLonger()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 20, length: 4000),
            Face(along: 25, thickness: 20, length: 100),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameHostFacesNearThicknessStay()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 4000, hostId: 7),
            Face(along: 195, thickness: 200, length: 4000, hostId: 7),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameHostRecessBelowWidthMinusSlackCollapses()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 4000, hostId: 7),
            Face(along: 174, thickness: 200, length: 400, hostId: 7),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameHostRecessUsesWiderOfThePair()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 50, length: 400, hostId: 7),
            Face(along: 40, thickness: 200, length: 4000, hostId: 7),
        ];

        Assert.Single(DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void DifferentHostRecessStays()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 4000, hostId: 7),
            Face(along: 150, thickness: 200, length: 4000, hostId: 8),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameHostNotchEndFacesAreDropped()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 200, hostId: 7),
            Face(along: 1000, thickness: 200, length: 200, hostId: 7),
            Face(along: 1050, thickness: 200, length: 200, hostId: 7),
            Face(along: 4000, thickness: 200, length: 200, hostId: 7),
        ];

        Assert.Equal([0, 3], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void SameHostNotchPairDropsBoth()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 200, hostId: 7),
            Face(along: 50, thickness: 200, length: 200, hostId: 7),
        ];

        Assert.Empty(DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void WallWithinGapDropsGrid()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 1000),
            Grid(along: 25),
        ];

        Assert.Equal([0], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void GridBeforeWallWithinGapIsDropped()
    {
        DimensionFacePick[] faces =
        [
            Grid(along: 0),
            Face(along: 10, thickness: 200, length: 1000),
        ];

        Assert.Equal([1], DimensionFacePick.Select(faces, Gap));
    }

    [Fact]
    public void GridPastGapStaysBesideWall()
    {
        DimensionFacePick[] faces =
        [
            Face(along: 0, thickness: 200, length: 1000),
            Grid(along: 26),
        ];

        Assert.Equal([0, 1], DimensionFacePick.Select(faces, Gap));
    }

    private static DimensionFacePick Face(double along, double thickness, double length, long hostId = 0) =>
        new(thickness, length, along, hostId);

    private static DimensionFacePick Grid(double along) =>
        new(Thickness: 0, FaceLength: 1000, Along: along, HostId: 9, IsGrid: true);
}
