using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutTests
{
    [Fact]
    public void FitPoolIsOnlyStaffWithoutLeader()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None));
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
        var result = LabelBatchLayout.Run(labels, [[], [new LabelBox(80, -20, 120, 20)]]);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Null(result.Placements[1]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelSolveStatus.Unresolved, UnresolvedPlan(result).SearchStatus);
        Assert.Equal(LabelSolveStatus.Feasible, AppliedPlan(result).SearchStatus);
    }

    [Fact]
    public void IsolatedShortMovesAlong()
    {
        LayoutLabel label = Label(0, 0, 0, 0.7);
        var result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.HasLeader);
        Assert.Equal(0, result.Placements[0]!.Phase);
        Assert.True(Math.Abs(result.Placements[0]!.AlongShift) > 0);
    }

    [Fact]
    public void ClusteredInteriorShortsShiftTowardOppositeFits()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0, 0, 10) with { ChainId = 0, Sequence = 0, ChainKey = "c" },
            Label(1, 8, 0, 0.7) with { ChainId = 0, Sequence = 1, ChainKey = "c" },
            Label(2, 10, 0, 0.7) with { ChainId = 0, Sequence = 2, ChainKey = "c" },
            Label(3, 18, 0, 10) with { ChainId = 0, Sequence = 3, ChainKey = "c" },
        ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        Assert.True(result.Placements[1]!.Row >= 1);
        Assert.True(result.Placements[2]!.Row >= 1);
        AssertClear(result);
    }

    [Fact]
    public void MiddleOfThreeShortsShiftsTowardCloserFit()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0, 0, 10) with { ChainId = 0, Sequence = 0, ChainKey = "c" },
            Label(1, 6, 0, 2) with { ChainId = 0, Sequence = 1, ChainKey = "c" },
            Label(2, 12, 0, 1) with { ChainId = 0, Sequence = 2, ChainKey = "c" },
            Label(3, 14, 0, 0.5) with { ChainId = 0, Sequence = 3, ChainKey = "c" },
            Label(4, 20, 0, 10) with { ChainId = 0, Sequence = 4, ChainKey = "c" },
        ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        Assert.True(result.Placements[3]!.AlongShift > 0);
        AssertClear(result);
    }

    [Fact]
    public void IsolatedInteriorShortMovesPerpendicular()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0, 0, 10) with { ChainId = 0, Sequence = 0, ChainKey = "c" },
            Label(1, 12, 0, 0.7) with { ChainId = 0, Sequence = 1, ChainKey = "c" },
            Label(2, 24, 0, 10) with { ChainId = 0, Sequence = 2, ChainKey = "c" },
        ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.False(result.Placements[2]!.HasLeader);
        Assert.True(result.Placements[1]!.HasLeader);
        Assert.True(result.Placements[1]!.Row >= 1);
        Assert.Equal(LabelKind.InnerShort, result.Placements[1]!.Kind);
    }

    [Fact]
    public void IsolatedInteriorShortShiftsTowardLongerFit()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0, 0, 10) with { ChainId = 0, Sequence = 0, ChainKey = "c" },
            Label(1, 12, 0, 0.7) with { ChainId = 0, Sequence = 1, ChainKey = "c" },
            Label(2, 24, 0, 20) with { ChainId = 0, Sequence = 2, ChainKey = "c" },
        ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift > 0);
        Assert.True(result.Placements[1]!.Row >= 1);
        Assert.Equal(LabelKind.InnerShort, result.Placements[1]!.Kind);
    }

    [Fact]
    public void FitStaysThenShortMovesAroundIt()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0, 0, 10),
            Label(1, 2, 0, 0.7) with { ChainId = 0, Sequence = 1, ChainKey = "c0" },
        ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Equal(LabelCandidates.Default(labels[0]).Position, result.Placements[0]!.Position);
        Assert.True(result.Placements[1]!.HasLeader);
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
    public void LaterShortIsPlacedWhenEarlierIsFullyBlocked()
    {
        LayoutLabel blocked = Label(0, 0, 0, 0.7);
        LayoutLabel free = Label(1, 10000, 0, 0.7);
        var result = LabelBatchLayout.Run(
            [blocked, free],
            [[new LabelBox(-500, -500, 500, 500)], []]);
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
        IReadOnlyList<LabelBox> empty = [];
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
