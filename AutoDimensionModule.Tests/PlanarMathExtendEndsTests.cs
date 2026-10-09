using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanarMathExtendEndsTests
{
    [Fact]
    public void ExtendsDiagonalByLengthOnEachEnd()
    {
        var start = new XYZ(0, 0, 0);
        var end = new XYZ(3, 4, 0);

        (XYZ extendedStart, XYZ extendedEnd) = PlanarMath.ExtendEnds(start, end, overhang: 1);

        Assert.Equal(-0.6, extendedStart.X, precision: 9);
        Assert.Equal(-0.8, extendedStart.Y, precision: 9);
        Assert.Equal(3.6, extendedEnd.X, precision: 9);
        Assert.Equal(4.8, extendedEnd.Y, precision: 9);
        Assert.Equal(7, extendedStart.DistanceTo(extendedEnd), precision: 9);
    }

    [Fact]
    public void DegenerateSegmentStaysUnchanged()
    {
        var point = new XYZ(1, 2, 0);
        (XYZ start, XYZ end) = PlanarMath.ExtendEnds(point, point, overhang: 50);
        Assert.Equal(point, start);
        Assert.Equal(point, end);
    }
}
