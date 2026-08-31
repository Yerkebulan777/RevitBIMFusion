using Autodesk.Revit.DB;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanarMathTests
{
    [Fact]
    public void ProperlyIntersectingSegmentsCross()
    {
        Assert.True(PlanarMath.SegmentsProperlyIntersect(
            new XYZ(0, 0, 0), new XYZ(10, 10, 0),
            new XYZ(0, 10, 0), new XYZ(10, 0, 0),
            1e-9));
    }

    [Fact]
    public void ParallelSegmentsDoNotProperlyIntersect()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new XYZ(0, 0, 0), new XYZ(0, 10, 0),
            new XYZ(4, 0, 0), new XYZ(4, 12, 0),
            1e-9));
    }

    [Fact]
    public void CollinearStackedSegmentsDoNotProperlyIntersect()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new XYZ(0, 0, 0), new XYZ(0, 8, 0),
            new XYZ(0, 0, 0), new XYZ(0, 14, 0),
            1e-9));
    }

    [Fact]
    public void SharingAnEndpointIsNotAProperIntersection()
    {
        Assert.False(PlanarMath.SegmentsProperlyIntersect(
            new XYZ(0, 0, 0), new XYZ(0, 8, 0),
            new XYZ(0, 0, 0), new XYZ(10, 8, 0),
            1e-9));
    }
}
