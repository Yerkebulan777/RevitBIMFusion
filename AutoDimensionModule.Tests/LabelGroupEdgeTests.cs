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
    public void EdgeWithShortNeighborTriesFiveAlongStepsPerRowThenReverseSideThenFarRows()
    {
        LayoutLabel[] chain = Pair(5);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[2];
        Assert.True(role.GroupEdge);

        var slots = LabelCandidates.BuildCandidates(chain[2], role);
        Assert.Equal(4 * LabelLayoutConfig.MaxRows * LabelLayoutConfig.EdgeAlongSteps, slots.Count);
        // Row by row: outward steps first, then the reverse direction of the same row.
        Assert.All(slots.Take(5), candidate => Assert.Equal((1, 1, true), (candidate.Row, candidate.Side, candidate.AlongShift > 0)));
        Assert.All(slots.Skip(5).Take(5), candidate => Assert.Equal((1, 1, false), (candidate.Row, candidate.Side, candidate.AlongShift > 0)));
        Assert.Equal(5, slots.Take(5).Select(candidate => candidate.Step).Distinct().Count());
        Assert.Equal((1, -1), (slots[30].Row, slots[30].Side));
        Assert.Equal((4, 1), (slots[60].Row, slots[60].Side));
        Assert.Equal((4, -1), (slots[60 + ((LabelLayoutConfig.MaxRows - 3) * 10)].Row, slots[60 + ((LabelLayoutConfig.MaxRows - 3) * 10)].Side));
    }

    [Fact]
    public void EdgeWithLongNeighborTriesRowOneThenLineStepsThenOppositeRowOne()
    {
        LayoutLabel[] chain = Pair(10);
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[2];
        var slots = LabelCandidates.BuildCandidates(chain[2], role);
        int along = LabelLayoutConfig.EdgeAlongSteps;
        int line = LabelLayoutConfig.EdgeLineSteps;
        Assert.Equal(along + line + along, slots.Count);
        Assert.All(slots.Take(along), candidate => Assert.Equal(1, candidate.Row));
        Assert.All(slots.Skip(along).Take(line), candidate => Assert.Equal(0, candidate.Row));
        var opposite = slots.Skip(along + line).ToList();
        Assert.All(opposite, candidate => Assert.Equal(1, candidate.Row));
        Assert.All(opposite, candidate => Assert.NotEqual(Math.Sign(slots[0].AlongShift), Math.Sign(candidate.AlongShift)));
    }

    [Fact]
    public void BlockedGroupEdgeRetriesOverChainEdgePartner()
    {
        LayoutLabel[] chain = [Label(0, 10, 0.7), Label(1, 10.7, 0.9), Label(2, 20, 5)];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(1, roles[0].GroupPartnerIndex);
        Assert.Equal(0, roles[1].GroupPartnerIndex);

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
