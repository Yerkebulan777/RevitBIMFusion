using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutTests
{
    [Fact]
    public void FitPoolIsStaffThenAlongWithinSegmentNoRows()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongDirection.None));
        Assert.Equal(LabelCandidates.Default(label), candidates[0]);
        Assert.False(candidates[0].HasLeader);
        double maxShift = label.Length * 0.5;
        Assert.All(candidates, c =>
        {
            Assert.Equal(0, c.Row);
            Assert.Equal(1, c.Side);
            Assert.True(Math.Abs(c.AlongShift) <= maxShift + LabelLayoutConfig.GeometryTolerance);
        });
        Assert.Contains(candidates, c => c.AlongShift < 0);
        Assert.Contains(candidates, c => c.AlongShift > 0);
    }

    [Fact]
    public void FitSlidesAlongWhenStaffCollidesWithEarlierText()
    {
        LayoutLabel first = Label(0, 0, 0, 10);
        LayoutLabel second = Label(1, 0, 0, 10);
        LabelLayoutResult result = Run([first, second]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.Default(first), result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.True(result.Placements[1]!.HasLeader);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(Math.Abs(result.Placements[1]!.AlongShift) > LabelLayoutConfig.GeometryTolerance);
        Assert.False(LabelGeometry.Conflicts(result.Placements[0]!, result.Placements[1]!));
    }

    [Fact]
    public void FitStaysStaffWhenClear()
    {
        LabelLayoutResult result = Run([Label(0, 0, 0, 10)]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.Default(Label(0, 0, 0, 10)), result.Placements[0]);
        Assert.False(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void FitPinsStaffWhenAlongFullyBlocked()
    {
        LayoutLabel fit = Label(0, 0, 0, 10);
        var wall = LabelQuad.FromBox(new XyBox(-500, -500, 500, 500));
        LabelLayoutResult result = LabelBatchLayout.Run([fit], [[wall]]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(LabelCandidates.Default(fit), result.Placements[0]);
        Assert.False(result.Placements[0]!.HasLeader);
    }

    [Fact]
    public void RowShortStaysOnPreferredSideWhenClear()
    {
        LayoutLabel[] labels = [Short(0, 0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[1]!.Side);
        AssertClear(result);
    }

    [Fact]
    public void LaterShortIsPlacedWhenEarlierIsFullyBlocked()
    {
        LayoutLabel blocked = Label(0, 0, 0, 0.7);
        LayoutLabel free = Label(1, 10000, 0, 0.7);
        var result = LabelBatchLayout.Run(
            [blocked, free],
            [[LabelQuad.FromBox(new XyBox(-500, -500, 500, 500))], []]);
        Assert.Null(result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.True(result.Placements[1]!.HasLeader);
        Assert.Equal(LabelSolveStatus.Unresolved, UnresolvedPlan(result).SearchStatus);
        Assert.Equal(LabelSolveStatus.Feasible, AppliedPlan(result).SearchStatus);
    }

    private static LabelComponentPlan AppliedPlan(LabelLayoutResult result) =>
        Assert.Single(result.Plans, plan => plan.SearchStatus == LabelSolveStatus.Feasible);

    private static LabelComponentPlan UnresolvedPlan(LabelLayoutResult result) =>
        Assert.Single(result.Plans, plan => plan.SearchStatus != LabelSolveStatus.Feasible);

    private static LayoutLabel Label(int id, double x, double y, double length) =>
        new(id, 0, 0, length, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"c{id}");

    private static LayoutLabel Short(int id, double x, int sequence) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "s");

    private static void AssertClear(LabelLayoutResult result)
    {
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}
