using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelChainEdgeNeighborTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void ShortNeighborFollowsMovedChainEdgeRegardlessOfRoom(bool start, int chars)
    {
        LayoutLabel[] chain = Chain(start, chars);
        int edgeIndex = start ? 0 : 2;
        var result = LabelLayoutTestKit.Run(chain);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);

        Assert.Equal(0, edge.Row);
        Assert.True(start ? edge.AlongShift < 0 : edge.AlongShift > 0);
        Assert.True(neighbor.Row > edge.Row);
        Assert.Equal(chars == 2 ? 0 : chain[1].AlongPitch, Math.Abs(edge.Position.X - neighbor.Position.X), 8);
        Assert.True(start ? neighbor.AlongShift < 0 : neighbor.AlongShift > 0);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DifferentDigitCountsUseHerringboneWhenColumnIsBlocked(bool start)
    {
        LayoutLabel[] chain = Chain(start, 3);
        int edgeIndex = start ? 0 : 2;
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[edgeIndex]!;
        double y = chain[1].RowPitch;
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(edge.Position.X + 1.2, y + 0.1, edge.Position.X + 1.4, y + 0.4))];
        var result = LabelBatchLayout.ArrangeLabels(chain, [[], wall, []]);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);

        Assert.Equal(1, neighbor.Row);
        Assert.Equal(chain[1].AlongPitch, Math.Abs(neighbor.Position.X - edge.Position.X), 8);
        Assert.True(start ? neighbor.AlongShift < 0 : neighbor.AlongShift > 0);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void BlockedColumnDoesNotSendNeighborBackTowardLongSegment()
    {
        LayoutLabel[] chain = Chain(false, 2);
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[2]!;
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(edge.Position.X - 2, 0.7, edge.Position.X + 2, 100))];
        var result = LabelBatchLayout.ArrangeLabels(chain, [[], wall, []]);
        Assert.Null(result.Placements[1]);
        Assert.NotNull(result.Placements[2]);
    }

    [Fact]
    public void ShortNeighborAlignsAboveFitEdgeMovedTowardChainInterior()
    {
        LayoutLabel[] chain =
        [
            Label(99, 10, 10, 3) with { ChainId = -1, ChainKey = "blocker" },
            Label(0, -5, 5, 3),
            Label(1, 5, 0.5, 3),
            Label(2, 10, 10.5, 3),
        ];
        LabelLayoutResult result = LabelLayoutTestKit.Run(chain);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, edge.Row);
        Assert.True(edge.AlongShift < 0);
        Assert.True(neighbor.Row > 0);
        Assert.Equal(edge.Position.X, neighbor.Position.X, 8);
        LabelLayoutTestKit.AssertClear(result);
    }

    private static LayoutLabel[] Chain(bool start, int chars)
    {
        double sign = start ? -1 : 1;
        LayoutLabel[] chain =
        [
            Label(0, -10 * sign, 5, 3),
            Label(1, 0, 0.5, chars) with { StaysInRoom = point => point.X * sign < 0, RoomAlong = start ? AlongDirection.Positive : AlongDirection.Negative },
            Label(2, 0.65 * sign, 0.8, 2),
        ];
        return start ? [chain[2] with { Sequence = 0 }, chain[1], chain[0] with { Sequence = 2 }] : chain;
    }

    private static LayoutLabel Label(int sequence, double x, double length, int chars) =>
        new(sequence, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), chars == 2 ? 2 : 3, 1, ChainKey: "edge", CharCount: chars);
}
