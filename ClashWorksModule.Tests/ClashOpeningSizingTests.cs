using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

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
    public void ComputeMergedRequiredNeverNarrowsTheDepthOfTheExistingTask()
    {
        var existing = new Box3D(0, 1, -2, 3, 4, 2);
        var incoming = new Box3D(2, 0, -1, 5, 3, 1);

        Box3D merged = ClashOpeningSizing.ComputeMergedRequired(existing, incoming);

        Assert.Equal(new Box3D(0, 0, -2, 5, 4, 2), merged);
    }

    [Fact]
    public void ComputeMergedRequiredWidensTheDepthToTheIncomingPlan()
    {
        var existing = new Box3D(0, 1, -1, 3, 4, 1);
        var incoming = new Box3D(2, 0, -2, 5, 3, 2);

        Box3D merged = ClashOpeningSizing.ComputeMergedRequired(existing, incoming);

        Assert.Equal(new Box3D(0, 0, -2, 5, 4, 2), merged);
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

    // Ranges that touch or overlap join; the rule itself is ClashOpeningSizing.Adjoins, here a fixed one keeps the merge checked.
    private static bool Touches((double Min, double Max) stack, (double Min, double Max) candidate) =>
        candidate.Min <= stack.Max && candidate.Max >= stack.Min;

    [Fact]
    public void MergeAdjoiningWithoutCandidatesKeepsTheDepth()
    {
        (double Min, double Max) result = ClashOpeningSizing.MergeAdjoining((0, 10), [], Touches);

        Assert.Equal((0, 10), result);
    }

    [Fact]
    public void MergeAdjoiningIgnoresAHostThatDoesNotAdjoin()
    {
        (double Min, double Max) result = ClashOpeningSizing.MergeAdjoining((0, 10), [(20, 30)], Touches);

        Assert.Equal((0, 10), result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MergeAdjoiningJoinsAChainWhateverTheOrder(bool reversed)
    {
        // (20, 30) touches only (10, 20), so it joins only after that one did, whichever the list lists first.
        (double Min, double Max)[] chain = [(10, 20), (20, 30)];
        if (reversed)
        {
            Array.Reverse(chain);
        }

        (double Min, double Max) result = ClashOpeningSizing.MergeAdjoining((0, 10), chain, Touches);

        Assert.Equal((0, 30), result);
    }
}
