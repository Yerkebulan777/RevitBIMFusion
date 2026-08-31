using AutoDimensionModule.Services;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class DimensionLineOverhangTests
{
    [Fact]
    public void ExtendsBothEndsAlongAxis()
    {
        var start = new XYZ(0, 0, 0);
        var end = new XYZ(10, 0, 0);

        (XYZ extendedStart, XYZ extendedEnd) =
            DimensionLineOverhang.Extend(start, end, overhang: 0.5);

        Assert.Equal(-0.5, extendedStart.X, precision: 9);
        Assert.Equal(0, extendedStart.Y, precision: 9);
        Assert.Equal(10.5, extendedEnd.X, precision: 9);
        Assert.Equal(0, extendedEnd.Y, precision: 9);
    }

    [Fact]
    public void ExtendsDiagonalByLengthOnEachEnd()
    {
        var start = new XYZ(0, 0, 0);
        var end = new XYZ(3, 4, 0);

        (XYZ extendedStart, XYZ extendedEnd) =
            DimensionLineOverhang.Extend(start, end, overhang: 1);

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
        (XYZ start, XYZ end) = DimensionLineOverhang.Extend(point, point, overhang: 50);
        Assert.Equal(point, start);
        Assert.Equal(point, end);
    }
}
