using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionLineOverhangTests
{
    [Fact]
    public void OverhangIsFiftyMillimetres() =>
        Assert.Equal(50, DimensionThresholds.DimensionLineOverhangMm);

    [Fact]
    public void CornerCloseThresholdIsFiveHundredMillimetres() =>
        Assert.Equal(500, DimensionThresholds.CornerGapCloseMm);

    [Fact]
    public void ExtendsBothEndsAlongAxis()
    {
        var start = new TopologyPoint(0, 0);
        var end = new TopologyPoint(10, 0);

        (TopologyPoint extendedStart, TopologyPoint extendedEnd) =
            DimensionLineOverhang.Extend(start, end, overhang: 0.5);

        Assert.Equal(-0.5, extendedStart.X, precision: 9);
        Assert.Equal(0, extendedStart.Y, precision: 9);
        Assert.Equal(10.5, extendedEnd.X, precision: 9);
        Assert.Equal(0, extendedEnd.Y, precision: 9);
    }

    [Fact]
    public void ExtendsDiagonalByLengthOnEachEnd()
    {
        var start = new TopologyPoint(0, 0);
        var end = new TopologyPoint(3, 4);

        (TopologyPoint extendedStart, TopologyPoint extendedEnd) =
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
        var point = new TopologyPoint(1, 2);
        (TopologyPoint start, TopologyPoint end) = DimensionLineOverhang.Extend(point, point, overhang: 50);
        Assert.Equal(point, start);
        Assert.Equal(point, end);
    }
}
