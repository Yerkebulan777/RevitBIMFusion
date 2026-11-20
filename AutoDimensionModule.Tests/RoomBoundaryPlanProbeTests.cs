using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomBoundaryWallProbeTests
{
    [Fact]
    public void ParallelWallReportsPerpendicularDistance()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryWallProbe.WallAxis wall = Wall(-1, 0.3, 1, 0.3);

        bool matches = RoomBoundaryWallProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(0.3, distance, 6);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(80)]
    public void DistanceIgnoresZDifferenceBetweenProbeAndWall(double endZ)
    {
        var probe = new RoomBoundaryWallProbe.ProbeSquare(new XYZ(0, 0, 12), new XYZ(1, 0, 0));
        var wall = new RoomBoundaryWallProbe.WallAxis(new XYZ(-1, 0.3, 40), new XYZ(1, 0.3, endZ));

        bool matches = RoomBoundaryWallProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(0.3, distance, 6);
    }

    [Fact]
    public void PerpendicularWallReportsDistanceToItsAxis()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryWallProbe.WallAxis wall = Wall(0.4, -1, 0.4, 1);

        Assert.True(RoomBoundaryWallProbe.TryWallDistance(probe, wall, out double distance));
        Assert.Equal(0.4, distance, 6);
    }

    [Fact]
    public void DiagonalWallDoesNotMatch()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryWallProbe.WallAxis wall = Wall(0, 0, 1, 1);

        Assert.False(RoomBoundaryWallProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void DistanceClampsToTheNearestAxisEnd()
    {
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryWallProbe.WallAxis wall = Wall(1, 1, 1, 2);

        bool matches = RoomBoundaryWallProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(Math.Sqrt(2), distance, 6);
    }

    [Fact]
    public void RotatedParallelWallMatches()
    {
        XYZ direction = new XYZ(1, 1, 0).Normalize();
        RoomBoundaryWallProbe.ProbeSquare probe = Probe(direction);
        var normal = new XYZ(-direction.Y, direction.X, 0);
        XYZ start = (direction * -1) + (normal * 0.3);
        XYZ end = direction + (normal * 0.3);
        var wall = new RoomBoundaryWallProbe.WallAxis(start, end);

        Assert.True(RoomBoundaryWallProbe.TryWallDistance(probe, wall, out double distance));
        Assert.Equal(0.3, distance, 6);
    }

    private static RoomBoundaryWallProbe.ProbeSquare Probe(XYZ direction) =>
        new(new XYZ(0, 0, 0), direction);

    private static RoomBoundaryWallProbe.WallAxis Wall(double x0, double y0, double x1, double y1) =>
        new(new XYZ(x0, y0, 0), new XYZ(x1, y1, 0));
}
