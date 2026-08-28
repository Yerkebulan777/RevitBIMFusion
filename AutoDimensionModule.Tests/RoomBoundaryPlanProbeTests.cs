using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomBoundaryPlanProbeTests
{
    [Fact]
    public void ParallelWallReportsPerpendicularDistance()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new TopologyPoint(1, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(-1, 0.3, 1, 0.3);

        bool matches = RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(0.3, distance, 6);
    }

    [Fact]
    public void PerpendicularWallMatches()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new TopologyPoint(1, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, -1, 0, 1);

        Assert.True(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void DiagonalWallDoesNotMatch()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new TopologyPoint(1, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, 0, 1, 1);

        Assert.False(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void AlmostPerpendicularWallDoesNotMatch()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new TopologyPoint(1, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(0, -1, 1e-8, 1);

        Assert.False(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out _));
    }

    [Fact]
    public void DistanceClampsToTheNearestAxisEnd()
    {
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(new TopologyPoint(1, 0));
        RoomBoundaryPlanProbe.WallAxis wall = Wall(1, 1, 1, 2);

        bool matches = RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance);

        Assert.True(matches);
        Assert.Equal(Math.Sqrt(2), distance, 6);
    }

    [Fact]
    public void RotatedParallelWallMatches()
    {
        TopologyPoint direction = new TopologyPoint(1, 1).Normalize();
        RoomBoundaryPlanProbe.ProbeSquare probe = Probe(direction);
        var normal = new TopologyPoint(-direction.Y, direction.X);
        TopologyPoint start = (direction * -1) + (normal * 0.3);
        TopologyPoint end = direction + (normal * 0.3);
        var wall = new RoomBoundaryPlanProbe.WallAxis(start, end);

        Assert.True(RoomBoundaryPlanProbe.TryWallDistance(probe, wall, out double distance));
        Assert.Equal(0.3, distance, 6);
    }

    private static RoomBoundaryPlanProbe.ProbeSquare Probe(TopologyPoint direction) =>
        new(new TopologyPoint(0, 0), direction);

    private static RoomBoundaryPlanProbe.WallAxis Wall(double x0, double y0, double x1, double y1) =>
        new(new TopologyPoint(x0, y0), new TopologyPoint(x1, y1));
}
