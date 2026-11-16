using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelGroupEdgeTests
{
    private static LayoutLabel Label(int sequence, double x, double length) =>
        new(sequence, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "g", CharCount: 3);

    private static LayoutLabel[] Pair(double neighbor, double rightLength = 0.7) =>
    [
        Label(0, 0, neighbor),
        Label(1, 10, 0.7),
        Label(2, 10.7, rightLength),
        Label(3, 20, neighbor),
    ];

    [Fact]
    public void RowShortWithoutLongNeighborUsesShortRaisedOrder()
    {
        LayoutLabel[] chain = Pair(5);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[2];
        Assert.Equal(LabelKind.RowShort, role.Kind);

        var slots = LabelCandidates.BuildCandidates(chain[2], role);
        Assert.DoesNotContain(slots, candidate => candidate.Row == 0);
        // Row order for IsolatedShort/RowShort: +1 (10), -1 (10), +2 (10), +3 (10), +4(1..3: 6), +5(1..3: 6), -2(1..3: 6), -3(1..3: 6).
        Assert.Equal((1, 1), (slots[0].Row, slots[0].Side));
        Assert.Equal((1, -1), (slots[10].Row, slots[10].Side));
        Assert.Equal((2, 1), (slots[20].Row, slots[20].Side));
        Assert.Equal((3, 1), (slots[30].Row, slots[30].Side));
        Assert.Equal((4, 1), (slots[40].Row, slots[40].Side));
        Assert.Equal((5, 1), (slots[46].Row, slots[46].Side));
        Assert.Equal((2, -1), (slots[52].Row, slots[52].Side));
        Assert.Equal((3, -1), (slots[58].Row, slots[58].Side));
    }

    [Fact]
    public void RowShortWithLongNeighborTriesLineThreeStepsBeforeRaisedRows()
    {
        LayoutLabel[] chain = Pair(10);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[2];
        var slots = LabelCandidates.BuildCandidates(chain[2], role);
        int line = LabelLayoutConfig.NeighborFitAlongSteps;
        Assert.All(slots.Take(line), candidate => Assert.Equal(0, candidate.Row));
        Assert.Equal(1, slots[line].Row);
        Assert.Equal(1, slots[line].Side);
    }

    [Fact]
    public void BlockedIsolatedShortStacksOverChainEndPartner()
    {
        LayoutLabel[] chain = [Label(0, 10, 0.7), Label(1, 10.7, 0.9), Label(2, 20, 5)];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.ChainEndShort, roles[0].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[1].Kind);

        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(11.5, -100, 1000, 100))];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [wall, wall, wall]);
        LabelCandidate edge = result.Placements[0]!;
        LabelCandidate blocked = result.Placements[1]!;
        Assert.True(edge.AlongShift < 0);
        Assert.True(blocked.AlongShift < 0);
        Assert.True(blocked.Row > edge.Row);
    }

    [Fact]
    public void BlockedEdgeStaysNearItsPlacedPartnerOnTheSameSide()
    {
        LayoutLabel[] chain = Pair(5, rightLength: 0.9);
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(11.5, -100, 1000, 100))];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [wall, wall, wall, wall]);

        LabelCandidate left = result.Placements[1]!;
        LabelCandidate right = result.Placements[2]!;
        Assert.True(left.AlongShift < 0);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(left.Side, right.Side);
    }
}
