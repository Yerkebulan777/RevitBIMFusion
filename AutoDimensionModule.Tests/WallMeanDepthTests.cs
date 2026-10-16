using Autodesk.Revit.DB;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class WallMeanDepthTests
{
    [Theory]
    [InlineData(0, 1, 1676, 1829)]
    [InlineData(2.8, 1, 1676, 1829)]
    [InlineData(4.985, 0.03, 1824, 1977)]
    [InlineData(9, 1, 1676, 1829)]
    [InlineData(9, 2, 1676, 1829)]
    [InlineData(-1, 2, 1676, 1829)]
    [InlineData(0, 10, 305, 457)]
    public void NearWallContributesOnlyItsOverlapLength(double start, double length, int expectedFace, int expectedAxis)
    {
        RoomLineCornerJoin.AxisSpan line = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0);
        PlanWallAxes.Axis near = new(new XYZ(start, 1.5, 0), XYZ.BasisX, length, 0.5);
        PlanWallAxes.Axis far = new(new XYZ(0, 6.5, 0), XYZ.BasisX, 10, 0.5);

        Assert.Equal(expectedFace, PlanWallAxes.FaceGapMm(line, [near, far, near]));
        Assert.Equal(expectedAxis, PlanWallAxes.AxisMeanGapMm(line, [near, far, near]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(135)]
    public void OverlapUsesNearestWallAndIsIndependentOfDirection(double degrees)
    {
        double angle = degrees * Math.PI / 180;
        XYZ along = new(Math.Cos(angle), Math.Sin(angle), 0);
        XYZ normal = new(-Math.Sin(angle), Math.Cos(angle), 0);
        RoomLineCornerJoin.AxisSpan line = new(along, normal, 20, 30, 8);
        PlanWallAxes.Axis Wall(double start, double length, double depth) => new(along * start + normal * (8 + depth), along, length, 0);
        PlanWallAxes.Axis[] walls = [Wall(20, 10, 6), Wall(22, 4, 2), Wall(24, 4, 1), Wall(20, 10, -1)];

        // 4 фута × 6 + 2 фута × 2 + 4 фута × 1, делённые на 10 футов.
        Assert.Equal(975, PlanWallAxes.FaceGapMm(line, walls));
        Assert.Equal(975, PlanWallAxes.AxisMeanGapMm(line, Enumerable.Reverse(walls).ToArray()));
    }

    [Fact]
    public void AlmostParallelCrossingWallsUseNearestDepthAcrossTheirWholeLength()
    {
        RoomLineCornerJoin.AxisSpan line = new(XYZ.BasisX, XYZ.BasisY, 0, 10000, 0);
        double length = Math.Sqrt(10000 * 10000 + 0.08 * 0.08);
        PlanWallAxes.Axis rising = new(new XYZ(0, 0.02, 0), new XYZ(10000 / length, 0.08 / length, 0), length, 0.03);
        PlanWallAxes.Axis falling = new(new XYZ(0, 0.1, 0), new XYZ(10000 / length, -0.08 / length, 0), length, 0.03);

        Assert.Equal(12, PlanWallAxes.AxisMeanGapMm(line, [rising, falling]));
        Assert.Equal(3, PlanWallAxes.FaceGapMm(line, [rising, falling]));
    }

    [Fact]
    public void WallOutsideLineDoesNotContribute()
    {
        RoomLineCornerJoin.AxisSpan line = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0);
        PlanWallAxes.Axis wall = new(new XYZ(10, 1, 0), XYZ.BasisX, 2, 0);

        Assert.Equal(int.MaxValue, PlanWallAxes.FaceGapMm(line, [wall]));
        Assert.Equal(int.MaxValue, PlanWallAxes.AxisMeanGapMm(line, [wall]));
    }
}
