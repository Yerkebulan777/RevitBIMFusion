using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class WallContourTipStitcherTests
{
    private const double MaxExtension = 1.5;
    private const double Tolerance = 1e-9;
    private const double MinTurnSin = 0.5;

    private static WallContourSourceSegment Wall(long id, double x0, double y0, double x1, double y1)
    {
        var start = new XYZ(x0, y0, 0);
        var end = new XYZ(x1, y1, 0);
        return new WallContourSourceSegment(id, start, end, (end - start).Normalize(), 0.3);
    }

    [Fact]
    public void RingClosureMeetsAtAxisCorner()
    {
        WallContourBuildResult? result = WallContourTipStitcher.TryStitch(
            [
                Wall(1, 0, 0, 10, 0),
                Wall(2, 10, 0, 10, 10),
                Wall(3, 10, 10, 0, 10),
                Wall(4, -0.2, 10, -0.2, 0.2),
            ],
            MaxExtension,
            Tolerance,
            [1],
            MinTurnSin);

        Assert.NotNull(result);
        Assert.All(result!.Edges, static edge => Assert.Equal(WallContourEdgeKind.Wall, edge.Kind));
        Assert.Equal(4, result.Edges.Count);
        Assert.Equal(-0.2, result.Edges[0].Start.X, 9);
        Assert.Equal(0, result.Edges[0].Start.Y, 9);
        Assert.Equal(-0.2, result.Edges[^1].End.X, 9);
        Assert.Equal(0, result.Edges[^1].End.Y, 9);
    }

    [Fact]
    public void CornerBeyondPartnerFarTipKeepsMeeting()
    {
        WallContourBuildResult? result = WallContourTipStitcher.TryStitch(
            [
                Wall(1, 0, 0, 10, 0),
                Wall(2, 10, 0.6, 10.866, 0.1),
                Wall(3, 10.866, 0.1, 10.866, 10),
                Wall(4, 10.866, 10, 0, 10),
                Wall(5, 0, 10, 0, 0),
            ],
            MaxExtension,
            Tolerance,
            [1],
            MinTurnSin);

        Assert.NotNull(result);
        Assert.True(result!.Edges[0].End.X <= 10 + 1e-9);
        WallContourEdge slanted = Assert.Single(result.Edges, static edge => edge.SourceId == 2);
        Assert.True((slanted.End - slanted.Start).DotProduct(new XYZ(0.866, -0.5, 0)) > 0);
    }

    [Fact]
    public void CollinearFacadeGapIsBridgedWithinFacadeLimit()
    {
        const double mm = 1 / 304.8;
        WallContourBuildResult? result = WallContourTipStitcher.TryStitch(
            [
                Wall(1, 125 * mm, -25 * mm, 29425 * mm, -25 * mm),
                Wall(2, 125 * mm, 14273 * mm, 12425 * mm, 14273 * mm),
                Wall(3, 14625 * mm, 14273 * mm, 29425 * mm, 14273 * mm),
                Wall(4, 29560 * mm, -125 * mm, 29560 * mm, 14375 * mm),
                Wall(5, -12 * mm, -125 * mm, -12 * mm, 14375 * mm),
            ],
            5000 * mm,
            Tolerance,
            [1, 4, 5],
            MinTurnSin);

        Assert.NotNull(result);
        Assert.Equal([1L, 2L, 3L, 4L, 5L], result!.Edges.Where(static edge => edge.Kind == WallContourEdgeKind.Wall).Select(static edge => edge.SourceId).Order());
        for (int i = 0; i < result.Edges.Count; i++)
        {
            Assert.True(result.Edges[i].End.IsAlmostEqualTo(result.Edges[(i + 1) % result.Edges.Count].Start), "ring breaks after edge " + i);
        }
    }
}
