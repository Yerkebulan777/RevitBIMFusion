using AutoDimensionModule.Lines;
using AutoDimensionModule.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelSlotSidePreferenceTests
{
    [Fact]
    public void LowerRowColumnGoesBeforeOwnRaisedSlots()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0.0, 0) with { Width = 2, Height = 1, Length = 0.7 },
            Short(1, 0.35, 1) with { Width = 2, Height = 1, Length = 0.7 },
            Short(2, 0.7, 2) with { Width = 2, Height = 1, Length = 0.7 },
            Fit(3, 8.0, 12),
        ];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [[], [], [], []]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.Equal(1, result.Placements[1]!.Row);
        Assert.Equal(result.Placements[0]!.Position.X, result.Placements[1]!.Position.X, 9);
    }

    [Fact]
    public void PreferredDirectionRowsComeBeforeReverseDirectionAndNextRow()
    {
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(RowShortLabel(), role);
        int Index(int row, bool preferred) => slots.ToList().FindIndex(c => c.Row == row && c.Step == 1 && c.Side > 0 && (c.AlongShift > 0) == preferred);

        // Row by row: each row preferred direction first, then the reverse one.
        Assert.True(Index(1, preferred: true) < Index(1, preferred: false));
        Assert.True(Index(1, preferred: false) < Index(2, preferred: true));
        Assert.True(Index(2, preferred: false) < Index(3, preferred: true));
    }

    [Fact]
    public void ColumnDoesNotClimbPastFreeOppositeRow()
    {
        double[] lengths = [200, 200, 200, 200, 200, 200, 1500];
        double x = 0;
        LayoutLabel[] chain = [.. lengths.Select((length, i) =>
        {
            var center = new LabelPoint(x + (length / 2), 0);
            x += length;
            return new LayoutLabel(i, 0, i, length, center, center, new LabelPoint(1, 0), new LabelPoint(0, 1), 439, 250, ChainKey: "c", CharCount: 3);
        })];
        IReadOnlyList<LabelQuad> walls =
        [
            LabelQuad.FromBox(new XyBox(78, 180, 623, 1419)),
            LabelQuad.FromBox(new XyBox(1566, 180, 4219, 1363)),
            LabelQuad.FromBox(new XyBox(-884, 180, 736, 967)),
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [.. chain.Select(_ => walls)]);

        // A column could climb to own row 4 while the other side is still free; the final pull takes the nearest free spot there.
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal((1, -1), (result.Placements[2]!.Row, result.Placements[2]!.Side));
    }

    [Fact]
    public void OwnSideStillBeatsOppositeAtSameRow()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    [Fact]
    public void OwnSideBeatsOppositeWhenDefaultTextSitsOffTheLine()
    {
        LayoutLabel label = RowShortLabel() with { DefaultPosition = new LabelPoint(0, 0.5) };
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate own = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        LabelCandidate opposite = slots.First(c => c.Side < 0 && c.Row == 1 && c.Step == 1 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(own, opposite) < 0);
    }

    [Fact]
    public void OwnFarStepBeatsOppositeFarRows()
    {
        LayoutLabel label = RowShortLabel();
        var role = new LabelRole(LabelKind.RowShort, AlongDirection.None, AlongDirection.Positive);
        IReadOnlyList<LabelCandidate> slots = LabelCandidates.BuildCandidates(label, role);

        LabelCandidate ownFar = slots.First(c => c.Side > 0 && c.Row == 1 && c.Step == LabelLayoutConfig.MaxAlongSteps && c.AlongShift > 0);
        LabelCandidate oppositeHigh = slots.First(c => c.Side < 0 && c.Row == 3 && c.Step == 3 && c.AlongShift > 0);
        Assert.True(LabelCandidates.ComparePreference(ownFar, oppositeHigh) < 0);
    }

    [Fact]
    public void DensePairAtChainStartStacksTowardTheEdge()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0.0, 0),
            Short(1, 0.7, 1),
            Short(2, 1.4, 2),
            Fit(3, 5.0, 10),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.EdgeShort, roles[0].Kind);
        Assert.Equal(AlongDirection.Negative, roles[0].Directions);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
    }

    private static LayoutLabel RowShortLabel() =>
        new(0, 0, 0, 0.7, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 2);

    private static LayoutLabel Short(int id, double x, int sequence) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 2);

    private static LayoutLabel Fit(int id, double x, double length) =>
        new(id, 0, id, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: 0);
}
