using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionFacePickTests
{
    [Fact]
    public void CloseFaceWithSameWeightKeepsLongerFace()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 800, Along: 0, HostId: 1),
            new(Thickness: 100, FaceLength: 1000, Along: 10, HostId: 2),
        ];
        var dropped = new string?[faces.Length];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, dropped);

        Assert.Equal([1], kept);
        Assert.Equal("near", dropped[0]);
        Assert.Null(dropped[1]);
    }

    [Fact]
    public void CloseFaceWithHigherWeightBeatsLongerAuxiliaryAndGrid()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 0, FaceLength: 50000, Along: 0, HostId: 1, IsGrid: true, Weight: BoundaryWeight.Auxiliary),
            new(Thickness: 100, FaceLength: 5000, Along: 10, HostId: 2, Weight: BoundaryWeight.Auxiliary),
            new(Thickness: 100, FaceLength: 400, Along: 20, HostId: 3, Weight: BoundaryWeight.Brickwork),
        ];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30);

        Assert.Equal([2], kept);
    }

    [Fact]
    public void GridCountsAsAuxiliaryAndLongerFaceWins()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 0, FaceLength: 50000, Along: 0, HostId: 1, IsGrid: true, Weight: BoundaryWeight.Auxiliary),
            new(Thickness: 100, FaceLength: 5000, Along: 10, HostId: 2, Weight: BoundaryWeight.Auxiliary),
        ];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30);

        Assert.Equal([0], kept);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29.4)]
    public void ProtectedFacesCloserThanMaxGapKeepOnlyOne(double gap)
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: 200, FaceLength: 1000, Along: gap, HostId: 2),
            new(Thickness: 200, FaceLength: 1000, Along: 1000, HostId: 3),
        ];
        var dropped = new string?[faces.Length];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, dropped, protectedFaces: [true, true, false]);

        Assert.Equal([0, 2], kept);
        Assert.Equal("near", dropped[1]);
    }

    [Fact]
    public void ProtectedFacesCloserThanMaxGapKeepHigherPriority()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 1000, Along: 0, HostId: 1, Weight: BoundaryWeight.Auxiliary),
            new(Thickness: 100, FaceLength: 1000, Along: 10, HostId: 2, Weight: BoundaryWeight.Insulation),
        ];
        var dropped = new string?[faces.Length];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, dropped, protectedFaces: [true, true]);

        Assert.Equal([1], kept);
        Assert.Equal("near", dropped[0]);
    }

    [Fact]
    public void ProtectedFacesFartherThanMaxGapStayTogether()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: 200, FaceLength: 1000, Along: 31, HostId: 2),
        ];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, protectedFaces: [true, true]);

        Assert.Equal([0, 1], kept);
    }

    [Fact]
    public void BothShortEndsOfSameHostAreEnds()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 200, FaceLength: 200, Along: 0, HostId: 7),
            new(Thickness: 200, FaceLength: 200, Along: 40, HostId: 7),
        ];
        var dropped = new string?[faces.Length];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, dropped);

        Assert.Empty(kept);
        Assert.Equal("ends", dropped[0]);
        Assert.Equal("ends", dropped[1]);
    }

    [Fact]
    public void ExcludedThinFaceCannotSuppressUsableNeighbour()
    {
        DimensionFacePick[] faces =
        [
            new(100, 1000, 0, HostId: 1),
            new(200, 1000, 10, HostId: 2),
            new(200, 1000, 1000, HostId: 3),
        ];
        var dropped = new string?[faces.Length];

        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(faces, 30, dropped, excluded: [true, false, false]);

        Assert.Equal([1, 2], kept);
        Assert.Equal("crossing", dropped[0]);
        Assert.Null(dropped[1]);
        Assert.Null(dropped[2]);
    }

    [Fact]
    public void SelectedCrossingFaceStaysWhenExclusionRevealsAnotherShortEnd()
    {
        DimensionFacePick[] faces =
        [
            new(200, 200, 0, HostId: 1),
            new(50, 1000, 40, HostId: 2),
            new(200, 200, 40, HostId: 1),
            new(200, 1000, 1000, HostId: 3),
        ];
        IReadOnlyList<int> original = DimensionFacePick.SelectUsableFaces(faces, 30);
        Assert.Equal([0, 1, 3], original);

        IReadOnlyList<int> selected = DimensionFacePick.SelectUsableFaces(faces, 30,
            excluded: [false, true, false, false], protectedFaces: [true, false, false, false]);

        Assert.Equal([0, 3], selected);
    }

    [Fact]
    public void CloseMainFacesKeepWallNearerToLine()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 200, FaceLength: 2000, Along: 0, HostId: 1, Weight: BoundaryWeight.Insulation, LineDistance: 500),
            new(Thickness: 200, FaceLength: 500, Along: 20, HostId: 2, Weight: BoundaryWeight.Brickwork, LineDistance: 100),
            new(Thickness: 200, FaceLength: 1000, Along: 1000, HostId: 3),
        ];

        Assert.Equal([1, 2], DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm));
    }

    [Fact]
    public void AuxiliaryNearerToLineLosesToMainFace()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 200, FaceLength: 2000, Along: 0, HostId: 1, Weight: BoundaryWeight.Auxiliary, LineDistance: 0),
            new(Thickness: 200, FaceLength: 500, Along: 20, HostId: 2, Weight: BoundaryWeight.Brickwork, LineDistance: 800),
            new(Thickness: 200, FaceLength: 1000, Along: 1000, HostId: 3),
        ];

        Assert.Equal([1, 2], DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm));
    }

    [Fact]
    public void EqualLineDistanceFallsBackToWeight()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 200, FaceLength: 2000, Along: 0, HostId: 1, Weight: BoundaryWeight.Brickwork, LineDistance: 100),
            new(Thickness: 200, FaceLength: 500, Along: 20, HostId: 2, Weight: BoundaryWeight.Insulation, LineDistance: 100),
            new(Thickness: 200, FaceLength: 1000, Along: 1000, HostId: 3),
        ];

        Assert.Equal([1, 2], DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm));
    }

    [Theory]
    [InlineData(29, 1)]
    [InlineData(29.6, 2)] // rounds to 30: a real segment
    [InlineData(30, 2)]
    [InlineData(31, 2)]
    public void FacesCollapseCloserThanFacePickMm(double gap, int expectedCount)
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 200, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: 200, FaceLength: 1000, Along: gap, HostId: 2),
        ];

        Assert.Equal(expectedCount, DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm).Count);
    }

    // Wall thinner than FacePickMm: both sides are one segment of its thickness and stay (fails without the wallSides rule).
    [Theory]
    [InlineData(20, 20)]
    [InlineData(20, 20.4)]
    [InlineData(20, 21)] // one mm of rounding slack
    public void TwoSidesOfThinWallKeepBothFaces(double thickness, double gap)
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: thickness, FaceLength: 900, Along: 125, HostId: 1),
            new(Thickness: thickness, FaceLength: 900, Along: 125 + gap, HostId: 1),
        ];

        Assert.Equal([0, 1], DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm));
    }

    [Theory]
    [InlineData(0, 1, 20)] // gap 0: a duplicate face, not a wall side
    [InlineData(10, 1, 20)] // gap differs from thickness: not the two sides
    [InlineData(20, 2, 20)] // other host: no wall-side exception
    public void CloseFacesThatAreNotWallSidesCollapse(double gap, int secondHost, double thickness)
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: thickness, FaceLength: 900, Along: 125, HostId: 1),
            new(Thickness: thickness, FaceLength: 900, Along: 125 + gap, HostId: secondHost),
        ];

        Assert.Single(DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm));
    }

    [Fact]
    public void TwoEndFacesOfThinWallStillGoByEndsRule()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 20, FaceLength: 20, Along: 125, HostId: 1),
            new(Thickness: 20, FaceLength: 20, Along: 145, HostId: 1),
        ];
        var dropped = new string?[faces.Length];

        Assert.Empty(DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm, dropped));
        Assert.All(dropped, static reason => Assert.Equal("ends", reason));
    }

    // Notch in one thick wall (gap 30 + 15 < 100), both faces protected: a gap of exactly maxGap is a real segment.
    [Fact]
    public void ProtectedNotchFacesAtExactlyMaxGapBothStay()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: 100, FaceLength: 1000, Along: 30, HostId: 1),
        ];

        Assert.Equal([0, 1], DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, protectedFaces: [true, true]));
    }

    [Fact]
    public void ProtectedFacesAtExactlyMaxGapBothStay()
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: 100, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: 200, FaceLength: 1000, Along: 30, HostId: 2),
        ];

        Assert.Equal([0, 1], DimensionFacePick.SelectUsableFaces(faces, maxGap: 30, protectedFaces: [true, true]));
    }

    // Выемка в толщине стены считается по FaceMatchMm: 55 + 15 < 100 — схлопывается, 55 + 15 > 60 — остаётся.
    [Theory]
    [InlineData(100, 1)]
    [InlineData(60, 2)]
    public void NotchInsideOneWallUsesFaceMatchMm(double thickness, int expectedCount)
    {
        DimensionFacePick[] faces =
        [
            new(Thickness: thickness, FaceLength: 1000, Along: 0, HostId: 1),
            new(Thickness: thickness, FaceLength: 1000, Along: 55, HostId: 1),
        ];

        Assert.Equal(expectedCount, DimensionFacePick.SelectUsableFaces(faces, DimensionThresholds.FacePickMm).Count);
    }
}
