using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanarMathTests
{
    [Fact]
    public void ProperlyIntersectingSegmentsCross()
    {
        Assert.True(PlanarMath.SegmentsProperlyIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(10, 10),
            new TopologyPoint(0, 10), new TopologyPoint(10, 0),
            1e-9));
    }

    [Fact]
    public void ParallelSegmentsDoNotProperlyIntersect()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(0, 10),
            new TopologyPoint(4, 0), new TopologyPoint(4, 12),
            1e-9));
    }

    [Fact]
    public void CollinearStackedSegmentsDoNotProperlyIntersect()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(0, 8),
            new TopologyPoint(0, 0), new TopologyPoint(0, 14),
            1e-9));
    }

    [Fact]
    public void SharingAnEndpointIsNotAProperIntersection()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new TopologyPoint(0, 0), new TopologyPoint(0, 8),
            new TopologyPoint(0, 0), new TopologyPoint(10, 8),
            1e-9));
    }
}
