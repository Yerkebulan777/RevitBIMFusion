using AutoDimensionModule.Perimeter;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PerimeterContourStitchTests
{
    private static WallContourSourceSegment Wall(long id, double x0, double y0, double x1, double y1)
    {
        var start = new XYZ(x0, y0, 0);
        var end = new XYZ(x1, y1, 0);
        return new WallContourSourceSegment(id, start, end, (end - start).Normalize(), 0.3);
    }

    [Fact]
    public void FacadeSourcesKeepHangingWallsAndSkipDropped()
    {
        WallContourSourceSegment south = Wall(1, 0, 0, 10, 0);
        WallContourSourceSegment northLeft = Wall(2, 0, 5, 4, 5);
        WallContourSourceSegment northRight = Wall(3, 6, 5, 10, 5);
        WallContourSourceSegment stub = Wall(4, 3, 0, 3, 1);
        WallContourSourceSegment column = Wall(5, 5, 2, 5, 3);
        var contour = new WallContourBuildResult(
            [new WallContourEdge(south.Start, south.End, WallContourEdgeKind.Wall, 1, south.WallDirection)],
            "open",
            [new WallContourHangInfo(2, northLeft.End, false, 2), new WallContourHangInfo(3, northRight.Start, true, 2), new WallContourHangInfo(4, stub.End, false, 1)],
            [new WallContourDroppedInfo(4)]);

        List<WallContourSourceSegment> picked = PerimeterContourStitch.FacadeSources([south, northLeft, northRight, stub, column], [column], contour);

        Assert.Equal([1L, 2L, 3L], picked.Select(static source => source.SourceId));
    }

    [Fact]
    public void StitchMustKeepEveryCloserWallItCouldUse()
    {
        WallContourSourceSegment south = Wall(1, 0, 0, 10, 0);
        WallContourSourceSegment east = Wall(2, 10, 0, 10, 5);
        WallContourSourceSegment interior = Wall(3, 5, 5, 5, 2);
        WallContourSourceSegment split = Wall(4, 0, 5, 0, 0);
        var closer = new WallContourBuildResult(
            [Edge(south), Edge(east), Edge(split)],
            "open",
            [new WallContourHangInfo(3, interior.End, false, 2)],
            []);
        var detour = new WallContourBuildResult([Edge(south), Edge(interior)], null, [], []);
        var full = new WallContourBuildResult([Edge(south), Edge(east), Edge(interior)], null, [], []);

        Assert.False(PerimeterContourStitch.KeepsCloserWalls(closer, detour, [south, east, interior]));
        Assert.True(PerimeterContourStitch.KeepsCloserWalls(closer, full, [south, east, interior]));
    }

    private static WallContourEdge Edge(WallContourSourceSegment source)
        => new(source.Start, source.End, WallContourEdgeKind.Wall, source.SourceId, source.WallDirection);
}
