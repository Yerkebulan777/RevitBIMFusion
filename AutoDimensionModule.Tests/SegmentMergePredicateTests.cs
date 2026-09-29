using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SegmentMergePredicateTests
{
    [Fact]
    public void ProjectIntoKeepsCoordinatesInSameBasis()
    {
        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            new XYZ(1, 0, 0),
            new XYZ(0, 1, 0),
            new XYZ(1, 0, 0),
            new XYZ(0, 1, 0),
            100,
            200,
            20);

        Assert.Equal(100, alongMin);
        Assert.Equal(200, alongMax);
        Assert.Equal(20, perpOffset);
    }

    [Fact]
    public void ContinuesAlongRejectsOverlapAndGapPastThreshold()
    {
        Assert.True(SegmentMergePredicate.ContinuesAlong(0, 10, 10, 20, 2));
        Assert.True(SegmentMergePredicate.ContinuesAlong(0, 10, 12, 20, 2));
        Assert.False(SegmentMergePredicate.ContinuesAlong(0, 10, 12.1, 20, 2));
        Assert.False(SegmentMergePredicate.ContinuesAlong(0, 10, 5, 15, 2));
    }

    [Fact]
    public void AlongConnectedAcceptsGapAtThreshold()
    {
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 12, 20, 2));
        Assert.True(SegmentMergePredicate.AlongConnected(0, 10, 8, 20, 2));
        Assert.False(SegmentMergePredicate.AlongConnected(0, 10, 12.1, 20, 2));
    }

    [Fact]
    public void AreParallelAcceptsAngleSlightlyBelowThreeDegrees()
    {
        double parallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);

        Assert.True(SegmentMergePredicate.AreParallel(AngleDirection(0), AngleDirection(2.9), parallelTolerance));
    }

    [Fact]
    public void AreParallelRejectsAngleSlightlyAboveThreeDegrees()
    {
        double parallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);

        Assert.False(SegmentMergePredicate.AreParallel(AngleDirection(0), AngleDirection(3.1), parallelTolerance));
    }

    [Fact]
    public void AreParallelAcceptsNearVerticalAntiParallelDirections()
    {
        double parallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);

        Assert.True(SegmentMergePredicate.AreParallel(AngleDirection(89), AngleDirection(-89), parallelTolerance));
    }

    [Fact]
    public void WeightedPerpOffsetFavorsLongerSegment()
    {
        double offset = SegmentMergePredicate.WeightedPerpOffset([(0, 10), (100, 1)]);

        Assert.Equal(100.0 / 11.0, offset, precision: 10);
    }

    private static XYZ AngleDirection(double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
    }
}
