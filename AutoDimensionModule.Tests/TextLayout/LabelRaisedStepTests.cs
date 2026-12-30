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
        // Рядом свободен только просвет x 1,55…4,85: обычные шаги 3 и 3,5 в него не попадают.
        XyBox[] obstacles =
        [
            new(-20, 0.1, 1.55, 3.9),
            new(4.85, 0.1, 20, 3.9),
            new(-20, -20, 20, -0.1),
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);

        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, chosen.Row);
        Assert.InRange(chosen.AlongShift, 3.05 - 1e-9, 3.35 + 1e-9);
        Assert.All(obstacles, obstacle => Assert.False(chosen.Box.Intersects(obstacle)));
    }

    [Theory]
    [InlineData(-0.2, 3.1, 1)] // Просвет на своей стороне, но сдвиг в нём меньше ширины текста.
    [InlineData(1.55, 4.85, -1)] // Сдвиг достаточный, но просвет на обратной стороне.
    public void FarLabelKeepsItsRowWhenCloserGapIsTooNearOrOpposite(double gapStart, double gapEnd, int gapSide)
    {
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        XyBox Wall(double minX, double maxX, int side) => side > 0 ? new(minX, 0.1, maxX, 3.9) : new(minX, -20, maxX, -0.1);
        XyBox[] obstacles = [Wall(-20, gapStart, gapSide), Wall(gapEnd, 20, gapSide), Wall(-20, 20, -gapSide)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[.. obstacles.Select(LabelQuad.FromBox)]]);

        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal((3, 1), (chosen.Row, chosen.Side));
    }

    // Участок этажа 1: текст «300» поперечного размера сдвинут вдоль своей линии, и линия проходит под двумя «200».
    [Fact]
    public void TwoShortLabelsStepAsideAcrossNeighborDimensionLine()
    {
        const double Mm = 1 / 304.8;
        double[] lengths = [1450, 200, 200, 100, 400, 100, 900];
        var labels = new List<LayoutLabel>();
        double start = 3175;
        foreach (double length in lengths)
        {
            double y = (start + (length / 2)) * Mm;
            labels.Add(new LayoutLabel(labels.Count, 0, labels.Count, length * Mm, new LabelPoint(18110 * Mm, y), new LabelPoint(18080 * Mm, y),
                new LabelPoint(0, 1), new LabelPoint(1, 0), (length == 1450 ? 585 : 439) * Mm, 330 * Mm, ChainKey: "v", CharCount: length == 1450 ? 4 : 3));
            start += length;
        }

        foreach ((double x, double length) in new[] { (19075d, 300d), (19275d, 100d) })
        {
            labels.Add(new LayoutLabel(labels.Count, 1, labels.Count - lengths.Length, length * Mm, new LabelPoint(x * Mm, 4665 * Mm), new LabelPoint(x * Mm, 4695 * Mm),
                new LabelPoint(1, 0), new LabelPoint(0, -1), 439 * Mm, 330 * Mm, ChainKey: "h", CharCount: 3));
        }

        LabelQuad Box(double minX, double minY, double maxX, double maxY) => LabelQuad.FromBox(new XyBox(minX * Mm, minY * Mm, maxX * Mm, maxY * Mm));
        IReadOnlyList<LabelQuad> walls =
        [
            Box(17045, 3506, 17145, 4625), Box(15050, 4625, 17145, 4825), Box(16945, 4825, 17145, 7275), Box(18675, 4575, 18925, 7275),
            Box(18925, 5525, 19325, 5625), Box(19225, 5125, 19325, 5525), Box(18925, 5025, 19325, 5125),
        ];
        ChainDimensionLine[] lines = [new(0, Box(18109, 3175, 18111, 6525)), new(1, Box(18775, 4664, 19475, 4666))];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, [.. labels.Select(_ => walls)], lines);

        LabelCandidate lower = result.Placements[1]!, upper = result.Placements[2]!, across = result.Placements[7]!;
        Assert.True(across.HasLeader && LabelGeometry.SitsOnOwnLine(across));
        Assert.Equal((1, 1), (lower.Row, lower.Side));
        Assert.Equal((2, 1), (upper.Row, upper.Side));
        Assert.True(lower.AlongShift <= -labels[1].Width + 1e-9 && upper.AlongShift <= -labels[2].Width + 1e-9);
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
