using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutTests
{
    [Fact]
    public void PinnedLongBuildReturnsOnlyStaffWithoutLeader()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None), pinned: true);
        Assert.Equal(LabelCandidates.Default(label), Assert.Single(candidates));
        Assert.False(candidates[0].HasLeader);
    }

    [Fact]
    public void BottomOffsetExtendsBoxBelowTextPosition()
    {
        var candidate = LabelCandidates.Default(Label(1, 0, 0, 10) with { BottomOffset = 0.4 });
        Assert.Equal(-0.4, candidate.Box.MinY, 8);
        Assert.Equal(0.6, candidate.Box.MaxY, 8);
    }

    [Fact]
    public void FreeLongStaysWithoutLeaderWhenShortIsUnresolved()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 10), Label(1, 100, 0, 0.7)];
        var result = LabelBatchLayout.Run(labels, [[], [new LabelBox(80, -20, 120, 20)]], TimeSpan.FromMilliseconds(500));
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Null(result.Placements[1]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelSolveStatus.Unresolved, UnresolvedPlan(result).SearchStatus);
        Assert.Equal(LabelSolveStatus.Feasible, AppliedPlan(result).SearchStatus);
    }

    [Fact]
    public void ConflictingLongMayLeaveStaff()
    {
        var result = Run([Label(0, 0, 0, 10), Label(1, 0, 0, 10) with { ChainId = 1 }]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Contains(result.Placements, candidate => candidate!.HasLeader);
    }

    [Fact]
    public void DiagnosticsCountCandidateAndCollisionChecks()
    {
        var result = Run([Label(0, 0, 0, 10), Label(1, 0, 0, 10) with { ChainId = 1 }]);
        Assert.True(result.Diagnostics.CandidateCount > 0);
        Assert.True(result.Diagnostics.CollisionChecks > 0);
    }

    [Fact]
    public void DiagnosticsCountObstacleChecks()
    {
        LayoutLabel[] labels = [Short(0, 0, 0)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[new LabelBox(-2, -2, 2, 2)]];
        var result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.True(result.Diagnostics.ObstacleChecks > 0);
    }

    [Fact]
    public void InnerShortStaysOnPreferredSideWhenClear()
    {
        LayoutLabel[] labels = [Short(0, 0, 0), Short(1, 0.7, 1), Short(2, 1.4, 2)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[1]!.Side);
        AssertClear(result);
    }

    [Fact]
    public void ZeroViewBudgetIsTimeLimit()
    {
        var result = LabelBatchLayout.Run([Label(0, 0, 0, 10)], [[]], TimeSpan.Zero);
        Assert.Null(result.Placements[0]);
        Assert.Equal(LabelSolveStatus.TimeLimit, Assert.Single(result.Plans).SearchStatus);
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
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }

    private static void AssertClear(LabelLayoutResult result)
    {
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Blocks(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}
