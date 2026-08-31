using AutoDimensionModule.Services;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class RoomBoundaryPlanProbeTests
{
    [Fact]
    public void ParallelWallReportsPerpendicularDistance()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(-1, 0.3, 1, 0.3);

        bool matches = RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(0.3, distance, 6);
    }

    [Fact]
    public void DistanceIgnoresZDifferenceBetweenProbeAndWall()
    {
        var probe = new RoomBoundaryPlanProbe.ProbeSquare(new XYZ(0, 0, 12), new XYZ(1, 0, 0));
        var wall = new RoomBoundaryPlanProbe.WallAxis(new XYZ(-1, 0.3, 40), new XYZ(1, 0.3, 40));

        bool matches = RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(0.3, distance, 6);
    }

    [Fact]
    public void PerpendicularWallMatches()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, -1, 0, 1);

        Assert.True(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void DiagonalWallDoesNotMatch()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, 0, 1, 1);

        Assert.False(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void AlmostPerpendicularWallDoesNotMatch()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, -1, 1e-8, 1);

        Assert.False(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void DistanceClampsToTheNearestAxisEnd()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new XYZ(1, 0, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(1, 1, 1, 2);

        bool matches = RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(Math.Sqrt(2), distance, 6);
    }

    [Fact]
    public void RotatedParallelWallMatches()
    {
        XYZ direction = new XYZ(1, 1, 0).Normalize();
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(direction);
        var normal = new XYZ(-direction.Y, direction.X, 0);
        XYZ start = (direction * -1) + (normal * 0.3);
        XYZ end = direction + (normal * 0.3);
        var wall = new RoomBoundaryPlanProbe.WallAxis(start, end);

        Assert.True(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance));
        Assert.Equal(0.3, distance, 6);
    }

    private static RoomBoundaryPlanProbe.ProbeSquare Probe(XYZ direction) =>
        new(new XYZ(0, 0, 0), direction);

    private static RoomBoundaryPlanProbe.WallAxis Wall(double x0, double y0, double x1, double y1) =>
        new(new XYZ(x0, y0, 0), new XYZ(x1, y1, 0));
}
