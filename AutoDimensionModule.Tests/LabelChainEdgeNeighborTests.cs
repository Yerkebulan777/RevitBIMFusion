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
        LayoutLabel[] chain = StackChain(start, chars);
        int edgeIndex = start ? 0 : 3;
        int neighborIndex = start ? 1 : 2;
        var result = LabelLayoutTestKit.Run(chain);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[edgeIndex]);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[neighborIndex]);

        Assert.Equal(0, edge.Row);
        Assert.True(start ? edge.AlongShift < 0 : edge.AlongShift > 0);
        Assert.True(neighbor.Row > edge.Row);
        Assert.Equal(0, Math.Abs(edge.Position.X - neighbor.Position.X), 8);
        Assert.True(start ? neighbor.AlongShift < 0 : neighbor.AlongShift > 0);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DifferentDigitCountsUseHerringboneWhenColumnIsBlocked(bool start)
    {
        LayoutLabel[] chain = StackChain(start, 3);
        int edgeIndex = start ? 0 : 3;
        int neighborIndex = start ? 1 : 2;
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[edgeIndex]!;
        double y = chain[neighborIndex].RowPitch;
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(edge.Position.X + 1.2, y + 0.1, edge.Position.X + 1.4, y + 0.4))];
        IReadOnlyList<LabelQuad>[] obstacles = [.. Enumerable.Range(0, chain.Length).Select(idx => idx == neighborIndex ? wall : [])];
        var result = LabelBatchLayout.ArrangeLabels(chain, obstacles);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[neighborIndex]);

        Assert.Equal(1, neighbor.Row);
        Assert.Equal(chain[neighborIndex].AlongPitch, Math.Abs(neighbor.Position.X - edge.Position.X), 8);
        Assert.True(start ? neighbor.AlongShift < 0 : neighbor.AlongShift > 0);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void BlockedColumnFallsBackTowardLongSegment()
    {
        LayoutLabel[] chain = Chain(false, 2);
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[2]!;
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(edge.Position.X - 2, 0.7, edge.Position.X + 2, 100))];
        var result = LabelBatchLayout.ArrangeLabels(chain, [[], wall, []]);
        Assert.NotNull(result.Placements[2]);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.True(neighbor.AlongShift < 0);
        LabelLayoutTestKit.AssertClear(result);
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

    [Fact]
    public void ColumnAdvancesHigherOnlyForOwnDimensionText()
    {
        // When row 1 is occupied by own text from the same chain, the column can advance to row 2.
        // But when row 1 is blocked by a foreign element, the column does not advance higher: it falls back.
        LayoutLabel[] ownChain =
        [
            Label(0, 0, 10, 0) with { Sequence = 0, ChainId = 1, ChainKey = "chain1" },
            Label(1, 10.4, 0.8, 3) with { Sequence = 1, ChainId = 1, ChainKey = "chain1" },
            Label(2, 11.2, 0.8, 3) with { Sequence = 2, ChainId = 1, ChainKey = "chain1" },
            Label(3, 12.0, 0.8, 3) with { Sequence = 3, ChainId = 1, ChainKey = "chain1" },
            Label(4, 12.8, 0.8, 3) with { Sequence = 4, ChainId = 1, ChainKey = "chain1" },
        ];
        var ownResult = LabelLayoutTestKit.Run(ownChain);
        Assert.Equal(0, ownResult.UnresolvedCount);
        Assert.Equal(0, ownResult.Placements[4]!.Row);
        Assert.Equal(1, ownResult.Placements[3]!.Row);
        Assert.Equal(2, ownResult.Placements[2]!.Row);

        // When row 1 is blocked by a foreign obstacle instead of own text, the column does not advance to row 2.
        double edgeX = ownResult.Placements[4]!.Position.X;
        double row1Y = ownChain[3].RowPitch;
        IReadOnlyList<LabelQuad> foreignObstacle =
        [
            LabelQuad.FromBox(new XyBox(edgeX - 1.5, row1Y - 0.5, edgeX + 1.5, row1Y + 0.5))
        ];
        LayoutLabel[] blockedChain =
        [
            ownChain[0],
            ownChain[1],
            ownChain[2],
            ownChain[3],
            ownChain[4],
        ];
        IReadOnlyList<LabelQuad> empty = [];
        var blockedResult = LabelBatchLayout.ArrangeLabels(blockedChain, [empty, empty, empty, foreignObstacle, empty]);
        Assert.Equal(0, blockedResult.UnresolvedCount);
        // Column was broken by foreign obstacle on row 1, so label 3 does NOT advance to row 2
        Assert.NotEqual(2, blockedResult.Placements[3]!.Row);
    }

    [Fact]
    public void ForeignCollisionAtEdgeColumnFallsBackAlongLineInsteadOfTransverseRow3()
    {
        LayoutLabel[] chain =
        [
            Label(0, -10, 8, 3) with { ChainId = 7021348, ChainKey = "7021348" },
            Label(1, 0, 0.7, 3) with { ChainId = 7021348, ChainKey = "7021348" },
            Label(2, 1.2, 0.8, 3) with { ChainId = 7021348, ChainKey = "7021348" },
        ];
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[2]!;
        Assert.Equal(0, edge.Row);
        Assert.True(edge.AlongShift > 0);

        // Foreign text blocks row 1 at the edge column location
        double edgeX = edge.Position.X;
        double row1Y = chain[1].RowPitch;
        IReadOnlyList<LabelQuad> foreignText =
        [
            LabelQuad.FromBox(new XyBox(edgeX - 1.5, row1Y - 0.5, edgeX + 1.5, row1Y + 0.5))
        ];

        var result = LabelBatchLayout.ArrangeLabels(chain, [[], foreignText, []]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);

        // Instead of advancing up to row 3, neighbor falls back along the dimension line (row 0 or row 1)
        // toward the long segment (opposite direction along shift < 0).
        Assert.True(neighbor.AlongShift < 0);
        Assert.True(neighbor.Row <= 1);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void PlacedForeignChainLabelBreaksColumnAndFallsBack()
    {
        // When row 1 contains a placed label from a FOREIGN chain (ChainId != OwnChainId),
        // OwnChainBlockerCheck flags HasForeignBlocker, stopping the column and triggering fallback.
        LayoutLabel[] chain =
        [
            Label(0, -10, 8, 2) with { ChainId = 1, ChainKey = "own" },
            Label(1, 0, 0.7, 2) with { ChainId = 1, ChainKey = "own" },
            Label(2, 1.2, 0.8, 2) with { ChainId = 1, ChainKey = "own" },
            // Foreign label placed at row 1 above edge 2
            Label(99, 1.6, 2.0, 2) with
            {
                ChainId = 9999,
                ChainKey = "foreign",
                DefaultPosition = new LabelPoint(1.6, 1.25),
                Origin = new LabelPoint(1.6, 1.25),
            },
        ];

        var result = LabelLayoutTestKit.Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);

        // Column is broken by foreign chain label, so neighbor does not advance to row 2 above it
        Assert.NotEqual(2, neighbor.Row);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void FallbackPlacesOnOppositeTransverseSideWhenSideOneIsBlocked()
    {
        // Edge moves positive.
        // Row 1 (side 1) and line (row 0) are blocked by obstacles.
        // Fallback with GroupEdge = false must successfully reach side = -1 instead of failing unresolved.
        LayoutLabel[] chain = Chain(false, 2);
        LabelCandidate edge = LabelLayoutTestKit.Run(chain).Placements[2]!;

        // Block entire positive Y side (side 1: column, herringbone, and transverse rows)
        // and also block line row 0 in negative direction
        IReadOnlyList<LabelQuad> obstacles =
        [
            LabelQuad.FromBox(new XyBox(-10, 0.5, 10, 50)), // Blocks all side = 1 rows
            LabelQuad.FromBox(new XyBox(-3, -0.4, 0.5, 0.4)), // Blocks row 0 along line
        ];

        var result = LabelBatchLayout.ArrangeLabels(chain, [[], obstacles, []]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate neighbor = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(-1, neighbor.Side);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void ColumnTargetsNearestOppositeDimensionBeforeFarMovedEdge()
    {
        // The edge (seq 3) slides outward (+); the moved Fit (seq 1) on the opposite side is nearer
        // when probing toward it, so the follower stacks cleanly over the nearer moved dimension.
        LayoutLabel[] chain =
        [
            Label(0, -15, 5, 3),
            Label(1, -4.5, 8, 3),
            Label(2, 0.25, 0.5, 2),
            Label(3, 0.9, 0.8, 2),
        ];
        IReadOnlyList<LabelQuad> fitBlock = [LabelQuad.FromBox(new XyBox(-5.5, 0.2, -3.9, 0.8))];
        var result = LabelBatchLayout.ArrangeLabels(chain, [[], fitBlock, [], []]);
        LabelCandidate anchor = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate edge = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.Equal(0, edge.Row);
        Assert.True(edge.AlongShift > 0);
        Assert.Equal(0, anchor.Row);
        Assert.True(Math.Abs(anchor.Position.X - chain[2].DefaultPosition.X) < Math.Abs(edge.Position.X - chain[2].DefaultPosition.X));

        LabelCandidate follower = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.True(follower.Row > 0);
        Assert.True(follower.Position.X < chain[2].DefaultPosition.X);
        Assert.Equal(anchor.Position.X, follower.Position.X, 8);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void NearestOppositeAnchorEscalatesRowsWhenColumnRowBlocked()
    {
        // Row 1 over the nearest moved opposite-side text is occupied by an own-chain label;
        // the next follower escalates cleanly to row 2 above it.
        LayoutLabel[] chain =
        [
            Label(0, -15, 5, 3),
            Label(1, -4.5, 8, 3),
            Label(2, -0.4, 0.5, 3),
            Label(3, 0.25, 0.5, 3),
            Label(4, 0.9, 0.5, 3),
            Label(5, 1.55, 0.5, 3),
            Label(6, 2.2, 0.8, 2),
        ];
        IReadOnlyList<LabelQuad> fitBlock = [LabelQuad.FromBox(new XyBox(-5.5, 0.2, -3.9, 0.8))];
        IReadOnlyList<LabelQuad>[] obstacles = [.. Enumerable.Range(0, chain.Length).Select(idx => idx == 1 ? fitBlock : [])];
        var result = LabelBatchLayout.ArrangeLabels(chain, obstacles);
        LabelCandidate anchor = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate row1 = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate row2 = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.Equal(1, row1.Row);
        Assert.Equal(2, row2.Row);
        Assert.Equal(anchor.Position.X, row1.Position.X, 8);
        Assert.Equal(anchor.Position.X, row2.Position.X, 8);
        LabelLayoutTestKit.AssertClear(result);
    }

    private static LayoutLabel[] StackChain(bool start, int chars)
    {
        double sign = start ? -1 : 1;
        LayoutLabel[] chain =
        [
            Label(0, -10 * sign, 5, 3),
            Label(1, -0.5 * sign, 0.5, chars),
            Label(2, 0, 0.5, chars),
            Label(3, 0.65 * sign, 0.8, 2),
        ];
        return start
            ? [chain[3] with { Sequence = 0 }, chain[2] with { Sequence = 1 }, chain[1] with { Sequence = 2 }, chain[0] with { Sequence = 3 }]
            : chain;
    }

    private static LayoutLabel[] Chain(bool start, int chars)
    {
        double sign = start ? -1 : 1;
        LayoutLabel[] chain =
        [
            Label(0, -10 * sign, 5, 3),
            Label(1, 0, 0.5, chars),
            Label(2, 0.65 * sign, 0.8, 2),
        ];
        return start ? [chain[2] with { Sequence = 0 }, chain[1], chain[0] with { Sequence = 2 }] : chain;
    }

    private static LayoutLabel Label(int sequence, double x, double length, int chars) =>
        new(sequence, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), chars == 2 ? 2 : 3, 1, ChainKey: "edge", CharCount: chars);
}
