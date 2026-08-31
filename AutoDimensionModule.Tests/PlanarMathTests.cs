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

    [Fact]
    public void PointInsideSquareIsInsidePolygon()
    {
        IReadOnlyList<XYZ> square =
        [
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            new XYZ(10, 10, 0),
            new XYZ(0, 10, 0),
        ];

        Assert.True(PlanarMath.IsPointInsidePolygon(new XYZ(5, 5, 0), square));
        Assert.False(PlanarMath.IsPointInsidePolygon(new XYZ(15, 5, 0), square));
    }

    [Fact]
    public void HoleXorPutsInteriorOfHoleOutside()
    {
        IReadOnlyList<IReadOnlyList<XYZ>> loops =
        [
            [
                new XYZ(0, 0, 0),
                new XYZ(10, 0, 0),
                new XYZ(10, 10, 0),
                new XYZ(0, 10, 0),
            ],
            [
                new XYZ(4, 4, 0),
                new XYZ(6, 4, 0),
                new XYZ(6, 6, 0),
                new XYZ(4, 6, 0),
            ],
        ];

        Assert.True(PlanarMath.IsPointInsidePolygon(new XYZ(1, 1, 0), loops));
        Assert.False(PlanarMath.IsPointInsidePolygon(new XYZ(5, 5, 0), loops));
    }
}
