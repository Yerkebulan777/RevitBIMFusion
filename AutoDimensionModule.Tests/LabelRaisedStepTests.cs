using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelRaisedStepTests
{
    // Линия и штатная рамка заняты; в ряду 1 столбы закрывают шаги ближе нужного. Обратная сторона закрыта тоже:
    // свободный ближний шаг обратной (ближе к середине) раньше дальнего шага своей.
    [Theory]
    [InlineData(1.3, 1.7, 5, 3.25, true)]
    [InlineData(0.4, 1.2, 4, 2.75, true)]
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

        LabelLayoutResult result = LabelBatchLayout.Run([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(step, chosen.Step);
        Assert.Equal(shift, Math.Abs(chosen.AlongShift), 9);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    // Только своя сторона закрыта до дальнего шага — дальний на своей хуже ближней обратной.
    [Fact]
    public void FarOwnRaisedLosesToNearOppositeSide()
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        XyBox[] obstacles =
        [
            new(-0.1, 0.4, 0.1, 0.6),
            new(-20, 0.1, -1.6, 0.2),
            new(1.6, 0.1, 20, 0.2),
            new(-20, 1.1, 1.7, 20),
        ];

        var role = new LabelRole(LabelKind.LineShort, AlongDirection.Both);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);
        LabelCandidate farOwn = Assert.Single(candidates, candidate => candidate.Row == 1 && candidate.Side == 1 && candidate.Step == LabelLayoutConfig.MaxAlongSteps && candidate.AlongShift > 0);
        Assert.All(obstacles, obstacle => Assert.False(farOwn.Box.Intersects(obstacle)));

        LabelLayoutResult result = LabelBatchLayout.Run([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(-1, chosen.Side);
        Assert.Equal(1, chosen.Row);
        Assert.Equal(1, chosen.Step);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RaisedPoolIncludesMaxAlongStepsInBothAlongDirections(bool terminal)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        LabelKind kind = terminal ? LabelKind.LineShort : LabelKind.RowShort;
        var role = new LabelRole(kind, AlongDirection.Both);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(label, role);

        foreach (double shift in new[] { 1.25, 3.25 })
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

        LabelLayoutResult result = LabelBatchLayout.Run([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);
        AssertOppositeInner(result, 0, obstacles);
    }

    [Fact]
    public void ChainEndUsesOppositeInnerWhenPreferredSideIsBlocked()
    {
        var origin = new LabelPoint(0, 0);
        LayoutLabel fit = new(0, 0, 0, 10, new LabelPoint(-8, 0), new LabelPoint(-8, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
        LayoutLabel terminal = new(1, 0, 1, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");
        XyBox[] obstacles =
        [
            new(-1, 0.15, 1, 0.85),
            new(1.4, -0.1, 20, 1.1),
            new(-20, 1.2, 20, 20),
        ];

        LabelLayoutResult result = LabelBatchLayout.Run([fit, terminal], [[], [.. obstacles.Select(LabelQuad.FromBox)]]);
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
