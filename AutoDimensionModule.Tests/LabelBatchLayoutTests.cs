using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutTests
{
    [Fact]
    public void FitPoolIsOnlyStaffWithoutLeader()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongDirection.None));
        Assert.Equal(LabelCandidates.Default(label), Assert.Single(candidates));
        Assert.False(candidates[0].HasLeader);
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

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelQuad> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }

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
