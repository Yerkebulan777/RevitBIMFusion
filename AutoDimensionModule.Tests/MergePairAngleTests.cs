using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class MergePairAngleTests
{
    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.5, true)]
    [InlineData(0.51, false)]
    [InlineData(3.0, false)]
    [InlineData(90.0, false)]
    [InlineData(180.0, false)]
    public void CoDirectionalAcceptsWithinHalfDegree(double angleDeg, bool expected)
    {
        double dot = Math.Cos(angleDeg * Math.PI / 180.0);
        Assert.Equal(expected, RoomLineAngleTolerance.AreCoDirectional(dot));
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.49, true)]
    [InlineData(0.5, false)]
    [InlineData(0.51, false)]
    [InlineData(3.0, false)]
    public void ParallelAcceptsWithinHalfDegree(double angleDeg, bool expected)
    {
        var alongX = new TopologyPoint(1, 0);
        double radians = angleDeg * Math.PI / 180.0;
        var tilted = new TopologyPoint(Math.Cos(radians), Math.Sin(radians));
        Assert.Equal(
            expected,
            SegmentMergePredicate.AreParallel(alongX, tilted, RoomLineAngleTolerance.MergePairParallelSin));
    }
}
