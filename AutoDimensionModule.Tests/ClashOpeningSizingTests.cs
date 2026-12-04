using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningSizingTests
{
    [Fact]
    public void WallTaskSnapsBelowRequiredSillAndIncreasesHeightToKeepCoverage()
    {
        var required = new Box3D(0, 101, -10, 45, 151, 10);
        Box3D result = ClashOpeningSizing.Size(required, 3, 50, 10, isWall: true);

        Assert.Equal(new Box3D(-2.5, 93, -10, 47.5, 193, 10), result);
    }

    [Fact]
    public void FloorTaskSnapsAboveRequiredTopAndKeepsItsBottom()
    {
        var required = new Box3D(0, 0, -50, 45, 30, 173);
        Box3D result = ClashOpeningSizing.Size(required, 0, 50, 10, isWall: false);

        Assert.Equal(new Box3D(-2.5, -10, -50, 47.5, 40, 180), result);
    }

    [Fact]
    public void ZeroElevationStepKeepsTheOriginalFloorDepth()
    {
        var required = new Box3D(0, 0, -50, 45, 30, 173);
        Box3D result = ClashOpeningSizing.Size(required, 0, 50, 0, isWall: false);

        Assert.Equal(new Box3D(-2.5, -10, -50, 47.5, 40, 173), result);
    }

    [Fact]
    public void IsSquareInPlaneIgnoresDepthAndRejectsSkewedBox()
    {
        Assert.True(ClashOpeningSizing.IsSquareInPlane(new Box3D(0, 10, -5, 100, 110, 50)));
        Assert.False(ClashOpeningSizing.IsSquareInPlane(new Box3D(0, 10, -5, 100, 50, 5)));
    }

    [Theory]
    [InlineData(0, 0, 1, -50, 50, true)] // square-on pipe, section 100, box 150
    [InlineData(40, 0, 1, -50, 50, true)] // slope along one axis: drift ends stay 20 from the centre, 20 + 50 <= 75
    [InlineData(40, 40, 1, -70, 70, false)] // diagonal skew: 28.3 + 50 > 75, the section reaches the corners
    [InlineData(0, 0, 1, -50, 50, false, 30)] // centre shifted by the elevation snap: 30 + 50 > 75
    [InlineData(40, 0, 0.6, -50, 50, false)] // steep tilt stretches the section: 20 + 50 / 0.6 > 75
    public void AllowsRoundOnlyWhenTheSectionStaysInTheInscribedCircle(
        double driftX, double driftY, double cosTilt, double requiredMinY, double requiredMaxY, bool expected, double shiftY = 0)
    {
        var sized = new Box3D(-75, -75 + shiftY, 0, 75, 75 + shiftY, 300);
        var required = new Box3D(-50 - Math.Abs(driftX) / 2, requiredMinY, 0, 50 + Math.Abs(driftX) / 2, requiredMaxY, 300);
        var drift = new ClashOpeningPipeDrift(driftX, driftY, cosTilt);

        Assert.Equal(expected, ClashOpeningSizing.AllowsRound(sized, required, drift));
    }

    [Fact]
    public void AllowsRoundRejectsANonSquareBox() =>
        Assert.False(ClashOpeningSizing.AllowsRound(
            new Box3D(-75, -50, 0, 75, 50, 300), new Box3D(-50, -50, 0, 50, 50, 300), new ClashOpeningPipeDrift(0, 0, 1)));

    [Fact]
    public void CircleCoversPipeHoldsTheSectionAcrossTheHost()
    {
        var required = new Box3D(-50, -50, 0, 50, 50, 200);
        var straight = new ClashOpeningPipeDrift(0, 0, 1);
        var sloped = new ClashOpeningPipeDrift(40, 0, 1);

        // A straight pipe: the section half-size is 50, so the circle starts there.
        Assert.True(ClashOpeningSizing.CircleCoversPipe(required, straight, new ClashOpeningCircle(0, 0, 50)));
        Assert.False(ClashOpeningSizing.CircleCoversPipe(required, straight, new ClashOpeningCircle(0, 0, 49.9)));

        // A sloped pipe: the axis drifts 40 across the host, the section narrows to 30 and its ends move out by 20.
        Assert.True(ClashOpeningSizing.CircleCoversPipe(required, sloped, new ClashOpeningCircle(0, 0, 50)));
        Assert.False(ClashOpeningSizing.CircleCoversPipe(required, sloped, new ClashOpeningCircle(0, 0, 49)));

        // A circle off the pipe axis has to be larger by the offset.
        Assert.True(ClashOpeningSizing.CircleCoversPipe(required, straight, new ClashOpeningCircle(20, 0, 70)));
        Assert.False(ClashOpeningSizing.CircleCoversPipe(required, straight, new ClashOpeningCircle(20.1, 0, 70)));

        // A pipe lying in the opening plane has no section a circle could hold.
        Assert.False(ClashOpeningSizing.CircleCoversPipe(required, new ClashOpeningPipeDrift(0, 0, 0), new ClashOpeningCircle(0, 0, 500)));
    }

    [Fact]
    public void CircleCoversRectangleJudgesByTheFarthestCorner()
    {
        var square = new Box3D(0, 0, 0, 10, 10, 10);

        Assert.True(ClashOpeningSizing.CircleCoversRequired(square, drift: null, new ClashOpeningCircle(5, 5, 7.0710678)));
        Assert.False(ClashOpeningSizing.CircleCoversRequired(square, drift: null, new ClashOpeningCircle(5, 5, 7)));

        // Centred on a corner: the opposite corner is 13 away.
        var offCentre = new Box3D(-3, -4, 0, 5, 12, 10);
        Assert.True(ClashOpeningSizing.CircleCoversRequired(offCentre, drift: null, new ClashOpeningCircle(0, 0, 13)));
        Assert.False(ClashOpeningSizing.CircleCoversRequired(offCentre, drift: null, new ClashOpeningCircle(0, 0, 12.9)));
    }

    [Fact]
    public void RequiredCircleRadiusMeasuresFromTheKeptCentreOfARoundTask()
    {
        var required = new Box3D(-50, -50, 0, 50, 50, 200);
        var centred = new ClashOpeningCircle(0, 0, 40);

        // A lone straight pipe: the half-size of its section, and the offset of a circle off its axis.
        Assert.Equal(50, ClashOpeningSizing.RequiredCircleRadius(required, new ClashOpeningPipeDrift(0, 0, 1), centred));
        Assert.Equal(70, ClashOpeningSizing.RequiredCircleRadius(required, new ClashOpeningPipeDrift(0, 0, 1), new ClashOpeningCircle(20, 0, 40)));

        // A sloped pipe: the drift of its ends makes up for the section it narrows.
        Assert.Equal(50, ClashOpeningSizing.RequiredCircleRadius(required, new ClashOpeningPipeDrift(40, 0, 1), centred));

        // Anything but a lone pipe needs the whole rectangle: its farthest corner from the centre.
        Assert.Equal(Math.Sqrt(2 * 50 * 50), ClashOpeningSizing.RequiredCircleRadius(required, null, centred));
        Assert.Equal(13, ClashOpeningSizing.RequiredCircleRadius(new Box3D(-3, -4, 0, 5, 12, 10), null, centred));
    }

    [Fact]
    public void RoundUpStepsAndNeverReturnsLessThanOneStep()
    {
        Assert.Equal(50, ClashOpeningSizing.RoundUp(45, 50));
        Assert.Equal(50, ClashOpeningSizing.RoundUp(50 - 1e-9, 50));
        Assert.Equal(100, ClashOpeningSizing.RoundUp(50.1, 50));
        Assert.Equal(50, ClashOpeningSizing.RoundUp(0, 50));
    }

    [Fact]
    public void CoversAndMatchesBoxRespectTolerance()
    {
        var outer = new Box3D(0, 0, 0, 10, 10, 10);
        var inner = new Box3D(0.1, 0.2, 0.3, 9.9, 9.8, 9.7);
        var protruding = new Box3D(-0.1, 0, 0, 10, 10, 10);

        Assert.True(ClashOpeningSizing.Covers(outer, inner));
        Assert.False(ClashOpeningSizing.Covers(outer, protruding));
        Assert.True(ClashOpeningSizing.MatchesBox(outer, new Box3D(0, 0, 0, 10, 10, 10)));
        Assert.False(ClashOpeningSizing.MatchesBox(outer, inner));
    }

    [Fact]
    public void CanMergeInOpeningPlaneChecksGapAndDepthOverlap()
    {
        var first = new Box3D(0, 0, -1, 2, 2, 1);
        var near = new Box3D(2.4, 0.5, -1, 4, 2.5, 1);
        var far = new Box3D(3.1, 0, -1, 5, 2, 1);
        var wrongDepth = new Box3D(2.2, 0, 2, 4, 2, 4);

        Assert.True(ClashOpeningSizing.CanMergeInOpeningPlane(first, near, maxGap: 0.5));
        Assert.False(ClashOpeningSizing.CanMergeInOpeningPlane(first, far, maxGap: 0.5));
        Assert.False(ClashOpeningSizing.CanMergeInOpeningPlane(first, wrongDepth, maxGap: 0.5));
    }

    [Fact]
    public void ComputeMergedRequiredUnionsPlaneAndKeepsHostDepth()
    {
        var existing = new Box3D(0, 1, -2, 3, 4, 2);
        var incoming = new Box3D(2, 0, -1, 5, 3, 1);

        Box3D merged = ClashOpeningSizing.ComputeMergedRequired(existing, incoming, minDepth: -1.5, maxDepth: 1.5);

        Assert.Equal(new Box3D(0, 0, -1.5, 5, 4, 1.5), merged);
    }

    [Fact]
    public void StoredPairsSupportLegacySingleAndDeduplicatedMultiPair()
    {
        Assert.Empty(ClashOpeningSizing.ParseStoredPairs(null));
        Assert.Equal(["a\nb"], ClashOpeningSizing.ParseStoredPairs("a\nb"));
        Assert.Equal(["a\nb", "c\nd"], ClashOpeningSizing.ParseStoredPairs("a\nb\n\nc\nd"));

        string formatted = ClashOpeningSizing.FormatStoredPairs(["a\nb", "c\nd", "a\nb", "  "]);
        Assert.Equal("a\nb\n\nc\nd", formatted);
    }

    [Fact]
    public void SquaredDistanceInOpeningPlaneOrdersClosestNeighborFirst()
    {
        var required = new Box3D(10, 10, -1, 12, 12, 1);
        var overlapping = new Box3D(11, 11, -1, 13, 13, 1);
        var closer = new Box3D(13, 10, -1, 14, 12, 1);
        var fartherDiagonal = new Box3D(13, 13, -1, 14, 14, 1);

        Assert.Equal(0, ClashOpeningSizing.SquaredDistanceInOpeningPlane(required, overlapping));
        Assert.Equal(1, ClashOpeningSizing.SquaredDistanceInOpeningPlane(required, closer));
        Assert.Equal(2, ClashOpeningSizing.SquaredDistanceInOpeningPlane(required, fartherDiagonal));
        Assert.True(
            ClashOpeningSizing.SquaredDistanceInOpeningPlane(required, closer)
            < ClashOpeningSizing.SquaredDistanceInOpeningPlane(required, fartherDiagonal));
    }

    [Fact]
    public void WallZeroElevationStepDoesNotSnapBottom()
    {
        var required = new Box3D(0, 101, -10, 45, 151, 10);
        Box3D result = ClashOpeningSizing.Size(required, 3, 50, 0, isWall: true);

        Assert.Equal(new Box3D(-2.5, 101, -10, 47.5, 151, 10), result);
    }

    [Fact]
    public void ExpandWithClearanceExpandsPlaneAndReplacesDepth()
    {
        var body = new Box3D(10, 20, -5, 30, 40, 5);
        Box3D expanded = ClashOpeningSizing.ExpandWithClearance(body, clearance: 2.5, minDepth: -12, maxDepth: 12);

        Assert.Equal(new Box3D(7.5, 17.5, -12, 32.5, 42.5, 12), expanded);
    }
}
