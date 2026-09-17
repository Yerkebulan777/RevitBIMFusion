using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRaisedStepTests
{
    [Fact]
    public void BlockedFirstTwoRaisedStepsUseThirdAlongStep()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, RowPitch: 1.5);
        LabelBox[] obstacles =
        [
            new(-0.1, 0.4, 0.1, 0.6),
            new(-20, 0.4, -1.6, 0.6),
            new(1.6, 0.4, 20, 0.6),
            new(-2.1, 1.6, -1.9, 20),
            new(1.9, 1.6, 2.1, 20),
        ];
        var budget = TimeSpan.FromSeconds(5);

        LabelLayoutResult result = LabelBatchLayout.Run([label], [obstacles], budget);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(3, chosen.Step);
        Assert.Equal(4.5, Math.Abs(chosen.AlongShift), 9);
        Assert.All(obstacles, obstacle => Assert.False(LabelGeometry.IntersectsObstacle(chosen, obstacle)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RaisedPoolIncludesThirdStepInBothAlongDirections(bool terminal)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelKind kind = terminal ? LabelKind.TerminalShort : LabelKind.InnerShort;
        var role = new LabelRole(kind, AlongEscape.Both);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);

        Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == -4.5);
        Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == 4.5);
    }

    [Fact]
    public void BlockedFirstFourRaisedStepsUseFifthAlongStep()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, RowPitch: 1.5);
        LabelBox[] obstacles =
        [
            new(-0.1, 0.4, 0.1, 0.6),
            new(-20, 0.1, -1.6, 0.2),
            new(1.6, 0.1, 20, 0.2),
            new(-5.1, 1.6, -1.9, 20),
            new(1.9, 1.6, 5.1, 20),
        ];
        var budget = TimeSpan.FromSeconds(5);

        LabelLayoutResult result = LabelBatchLayout.Run([label], [obstacles], budget);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(5, chosen.Step);
        Assert.Equal(7.5, Math.Abs(chosen.AlongShift), 9);
        Assert.All(obstacles, obstacle => Assert.False(LabelGeometry.IntersectsObstacle(chosen, obstacle)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RaisedPoolIncludesFiveStepsInBothAlongDirections(bool terminal)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelKind kind = terminal ? LabelKind.TerminalShort : LabelKind.InnerShort;
        var role = new LabelRole(kind, AlongEscape.Both);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);

        Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == -7.5);
        Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == 7.5);
        Assert.All(candidates.Where(candidate => candidate.Row > 0), candidate => Assert.InRange(candidate.Step, 1, 5));
    }

    [Fact]
    public void SingleShortUsesOppositeSideWhenPreferredRaisedIsBlocked()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, RowPitch: 1.5);
        LabelBox[] obstacles =
        [
            new(-1, 0.15, 1, 0.85),
            new(-20, -0.1, -1.4, 1.1),
            new(1.4, -0.1, 20, 1.1),
            new(-20, 1.2, 20, 20),
        ];

        LabelLayoutResult result = LabelBatchLayout.Run([label], [obstacles], TimeSpan.FromSeconds(5));
        AssertOppositeInner(result, 0, obstacles);
    }

    [Fact]
    public void ChainEndUsesOppositeInnerWhenPreferredSideIsBlocked()
    {
        var origin = new LabelPoint(0, 0);
        LayoutLabel fit = new(0, 0, 0, 10, origin, new LabelPoint(-8, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
        LayoutLabel terminal = new(1, 0, 1, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, RowPitch: 1.5, ChainKey: "c");
        LabelBox[] obstacles =
        [
            new(-1, 0.15, 1, 0.85),
            new(1.4, -0.1, 20, 1.1),
            new(-20, 1.2, 20, 20),
        ];

        LabelLayoutResult result = LabelBatchLayout.Run([fit, terminal], [[], obstacles], TimeSpan.FromSeconds(5));
        AssertOppositeInner(result, 1, obstacles);
    }

    private static void AssertOppositeInner(LabelLayoutResult result, int index, LabelBox[] obstacles)
    {
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[index]);
        Assert.Equal(-1, chosen.Side);
        Assert.Equal(LabelKind.InnerShort, chosen.Kind);
        Assert.True(chosen.Row >= 1);
        Assert.All(obstacles, obstacle => Assert.False(LabelGeometry.IntersectsObstacle(chosen, obstacle)));
    }
}
