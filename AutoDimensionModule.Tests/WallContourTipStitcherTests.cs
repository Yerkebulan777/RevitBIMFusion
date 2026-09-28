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

    // Пересечение осей 1 и 2 — (11.039, 0), за дальним концом стены 2: угол там развернул бы
    // сторону 2 назад вдоль стороны 1. Встреча остаётся в зазоре, сторона 1 не вытягивается.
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
}
