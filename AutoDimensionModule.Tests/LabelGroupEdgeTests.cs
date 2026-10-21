using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

// Край группы коротких у длинного соседа: порядок мест и повтор напарника.
public sealed class LabelGroupEdgeTests
{
    private static LayoutLabel Label(int sequence, double x, double length) =>
        new(sequence, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "g", CharCount: 3);

    // Fit, два коротких, Fit: у крайних коротких направление наружу, длинные соседи длиной neighbor.
    private static LayoutLabel[] Pair(double neighbor, double rightLength = 0.7) =>
    [
        Label(0, 0, neighbor),
        Label(1, 10, 0.7),
        Label(2, 10.7, rightLength),
        Label(3, 20, neighbor),
    ];

    [Fact]
    public void EdgeWithShortNeighborTriesFiveAlongStepsPerRowThenReverseSideThenFarRows()
    {
        LayoutLabel[] chain = Pair(5);
        LabelRole role = LabelClassifier.Classify(chain)[2];
        Assert.True(role.GroupEdge);

        var slots = LabelCandidates.Build(chain[2], role);
        Assert.Equal(2 * LabelLayoutConfig.MaxRows * LabelLayoutConfig.EdgeAlongSteps, slots.Count);
        Assert.All(slots, candidate => Assert.True(candidate.AlongShift > 0));
        Assert.All(slots.Take(5), candidate => Assert.Equal((1, 1), (candidate.Row, candidate.Side)));
        Assert.Equal(5, slots.Take(5).Select(candidate => candidate.Step).Distinct().Count());
        // Ряды 1…3 своей стороны, затем 1…3 обратной, затем 4…MaxRows своей, затем 4…MaxRows обратной.
        Assert.Equal((1, -1), (slots[15].Row, slots[15].Side));
        Assert.Equal((4, 1), (slots[30].Row, slots[30].Side));
        Assert.Equal((4, -1), (slots[30 + ((LabelLayoutConfig.MaxRows - 3) * 5)].Row, slots[30 + ((LabelLayoutConfig.MaxRows - 3) * 5)].Side));
    }

    [Fact]
    public void EdgeWithLongNeighborTriesRowOneThenThreeLineStepsOnly()
    {
        LayoutLabel[] chain = Pair(10);
        LabelRole role = LabelClassifier.Classify(chain)[2];
        var slots = LabelCandidates.Build(chain[2], role);
        Assert.Equal(LabelLayoutConfig.EdgeAlongSteps + LabelLayoutConfig.EdgeLineSteps, slots.Count);
        Assert.All(slots.Take(5), candidate => Assert.Equal(1, candidate.Row));
        Assert.All(slots.Skip(5), candidate => Assert.Equal(0, candidate.Row));
    }

    // Справа всё занято стеной: правый край остаётся на штатном, левый встаёт наружу, правый — над ним.
    // Партнёр — край цепочки (LineShort): связь двусторонняя, длинный ставится первым и повторяется над ним.
    [Fact]
    public void BlockedGroupEdgeRetriesOverChainEdgePartner()
    {
        LayoutLabel[] chain = [Label(0, 10, 0.7), Label(1, 10.7, 0.9), Label(2, 20, 5)];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(1, roles[0].GroupPartnerIndex);
        Assert.Equal(0, roles[1].GroupPartnerIndex);

        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(11.5, -100, 1000, 100))];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [wall, wall, wall]);
        LabelCandidate edge = result.Placements[0]!;
        LabelCandidate blocked = result.Placements[1]!;
        Assert.True(edge.AlongShift < 0);
        Assert.True(blocked.AlongShift < 0);
        Assert.True(blocked.Row > edge.Row);
    }

    [Fact]
    public void BlockedEdgeStacksOverItsPlacedPartner()
    {
        LayoutLabel[] chain = Pair(5, rightLength: 0.9);
        IReadOnlyList<LabelQuad> wall = [LabelQuad.FromBox(new XyBox(11.5, -100, 1000, 100))];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [wall, wall, wall, wall]);

        LabelCandidate left = result.Placements[1]!;
        LabelCandidate right = result.Placements[2]!;
        Assert.True(left.AlongShift < 0);
        Assert.Equal(left.AlongShift, right.AlongShift);
        Assert.True(right.Row > left.Row);
        Assert.Equal(left.Side, right.Side);
    }
}
