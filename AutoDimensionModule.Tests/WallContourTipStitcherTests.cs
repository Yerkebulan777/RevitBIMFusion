using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

// Сшивка торцов непараллельных осей встаёт в их пересечение: без косого GapConnector в углу.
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

    // Кольцо замыкается между торцами (-0.2, 0.2) и (0, 0): середина зазора даёт косую перемычку,
    // пересечение осей — общий угол (-0.2, 0).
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
}
