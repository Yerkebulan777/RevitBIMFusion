using AutoDimensionModule.Lines;
using AutoDimensionModule.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRaisedStepTests
{
    [Theory]
    [InlineData(1.05, 3.25, 5, 5, true)]
    [InlineData(0.15, 2.75, 4, 4.5, true)]
    public void BlockedNearRaisedStepsUseTheNextFree(double postInner, double postOuter, int step, double shift, bool blockOpposite)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        var obstacles = new List<XyBox>
        {
            new(-0.1, 0.4, 0.1, 0.6),
            new(-20, 0.1, -1.6, 0.2),
            new(1.6, 0.1, 20, 0.2),
            new(-postOuter, 1.1, -postInner, 20),
            new(postInner, 1.1, postOuter, 20),
        };
        if (blockOpposite)
        {
            obstacles.Add(new(-postOuter, -20, -postInner, -1.1));
            obstacles.Add(new(postInner, -20, postOuter, -1.1));
        }

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(step, chosen.Step);
        Assert.Equal(shift, Math.Abs(chosen.AlongShift), 9);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    [Fact]
    public void FarLabelMovesIntoCloserGapBetweenSteps()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        // Рядом свободен только просвет x −0,2…3,1: обычные шаги (от ширины текста) в него не попадают.
        XyBox[] obstacles =
        [
            new(-20, 0.1, -0.2, 3.9),
            new(3.1, 0.1, 20, 3.9),
            new(-20, -20, 20, -0.1),
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);

        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.InRange(chosen.AlongShift, 1.3 - 1e-9, 1.6 + 1e-9);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    [Fact]
    public void OwnSideRowsComeBeforeOppositeSide()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        XyBox[] obstacles =
        [
            new(-0.1, 0.4, 0.1, 0.6),
            new(-20, 0.1, -1.6, 0.2),
            new(1.6, 0.1, 20, 0.2),
            new(-20, 1.1, 1.45, 20),
        ];

        var role = new LabelRole(LabelKind.EdgeShort, AlongDirection.Both);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, role);
        LabelCandidate farOwn = Assert.Single(candidates, candidate => candidate.Row == 1 && candidate.Side == 1 && candidate.Step == LabelLayoutConfig.MaxAlongSteps && candidate.AlongShift > 0);
        Assert.All(obstacles, obstacle => Assert.False(farOwn.Box.Intersects(obstacle)));

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Side);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RaisedPoolIncludesMaxAlongStepsInBothAlongDirections(bool terminal)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelKind kind = terminal ? LabelKind.EdgeShort : LabelKind.RowShort;
        var role = new LabelRole(kind, AlongDirection.Both);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(label, role);

        foreach (double shift in new[] { 3.0, 5.0 })
        {
            Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == -shift);
            Assert.Contains(candidates, candidate => candidate.Row == 1 && candidate.AlongShift == shift);
        }
        Assert.All(
            candidates.Where(candidate => candidate.Row > 0),
            candidate => Assert.InRange(candidate.Step, 1, LabelLayoutConfig.MaxAlongSteps));
    }

    [Fact]
    public void SingleShortUsesOppositeSideWhenPreferredRaisedIsBlocked()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        XyBox[] obstacles =
        [
            new(-1, 0.15, 1, 0.85),
            new(-20, -0.1, -1.4, 1.1),
            new(1.4, -0.1, 20, 1.1),
            new(-20, 1.2, 20, 20),
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);
        AssertOppositeInner(result, 0, obstacles);
    }

    [Fact]
    public void ChainEndUsesOppositeInnerWhenPreferredSideIsBlocked()
    {
        var origin = new LabelPoint(0, 0);
        LayoutLabel fit = new(0, 0, 0, 5, new LabelPoint(-4, 0), new LabelPoint(-4, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
        LayoutLabel terminal = new(1, 0, 1, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
        XyBox[] obstacles =
        [
            new(-1, 0.15, 1, 0.85),
            new(1.4, -0.1, 20, 1.1),
            new(-20, 1.2, 20, 20),
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([fit, terminal], [[], [.. obstacles.Select(LabelQuad.FromBox)]]);
        AssertOppositeInner(result, 1, obstacles);
    }

    private static void AssertOppositeInner(LabelLayoutResult result, int index, XyBox[] obstacles)
    {
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[index]);
        Assert.Equal(-1, chosen.Side);
        Assert.True(chosen.Row >= 1);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }
}
