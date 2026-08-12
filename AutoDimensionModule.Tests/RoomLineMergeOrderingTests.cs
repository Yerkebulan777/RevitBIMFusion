using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineMergeOrderingTests
{
    [Fact]
    public void DirectionBucketIndexWrapsAxisAcrossZeroAnd180()
    {
        int nearZero = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(1.0));
        int near180 = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(179.0));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(nearZero);

        Assert.Contains(near180, new[] { prev, self, next });
    }

    [Fact]
    public void NearVerticalAntiParallelDirectionsShareNeighborBuckets()
    {
        int positive = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(89.0));
        int negative = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(-89.0));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(positive);

        Assert.Contains(negative, new[] { prev, self, next });
    }

    [Theory]
    [InlineData(0.0, 2.9)]
    [InlineData(0.0, 3.0)]
    [InlineData(10.0, 12.9)]
    public void DirectionsWithinThreeDegreesShareNeighborBuckets(double degreesA, double degreesB)
    {
        int a = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(degreesA));
        int b = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(degreesB));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(a);

        Assert.Contains(b, new[] { prev, self, next });
    }

    [Fact]
    public void LengthKeyPrefersShortWhenRequested()
    {
        Assert.True(RoomLineMergeOrdering.LengthKey(1.0, preferShort: true)
            < RoomLineMergeOrdering.LengthKey(5.0, preferShort: true));
        Assert.True(RoomLineMergeOrdering.LengthKey(5.0, preferShort: false)
            < RoomLineMergeOrdering.LengthKey(1.0, preferShort: false));
    }

    private static TopologyPoint AngleDirection(double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new TopologyPoint(Math.Cos(radians), Math.Sin(radians));
    }
}
