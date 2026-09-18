using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelStackColumnTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("50", 2)]
    [InlineData("250", 3)]
    public void VisibleCharCountMatchesStringLength(string? text, int count)
    {
        Assert.Equal(count, LabelLayoutConfig.VisibleCharCount(text));
    }

    [Fact]
    public void ConsecutiveSameCharCountShortsShareStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[1].StackGroupId, roles[3].StackGroupId);
        Assert.Equal(LabelKind.InnerShort, roles[1].Kind);
        Assert.Equal(LabelKind.InnerShort, roles[2].Kind);
        Assert.Equal(LabelKind.TerminalShort, roles[3].Kind);
        Assert.Equal(AlongEscape.Negative, roles[1].Preferred);
    }

    [Fact]
    public void DifferentCharCountDoesNotShareStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 3),
            Short(2, 8.7, 2, charCount: 2),
            Fit(3, 18, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(AlongEscape.Negative, roles[1].Preferred);
        Assert.Equal(AlongEscape.Positive, roles[2].Preferred);
    }

    [Fact]
    public void FitSplitsSameCharCountRuns()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Fit(1, 8, 10),
            Short(2, 18, 2, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
    }

    [Fact]
    public void ZeroCharCountDoesNotFormStackGroup()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 0),
            Short(1, 0.7, 1, charCount: 0),
            Short(2, 1.4, 2, charCount: 0),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.All(roles, role => Assert.Equal(0, role.StackGroupId));
    }

    [Fact]
    public void IsolatedShortWithCharCountHasNoStackGroup()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 12, 1, charCount: 2),
            Fit(2, 24, 10),
        ];
        Assert.Equal(0, LabelClassifier.Classify(chain)[1].StackGroupId);
    }

    [Fact]
    public void SameCharCountShortsStackOnLockedAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate first = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate second = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(first.AlongShift, second.AlongShift, 9);
        Assert.Equal(first.Side, second.Side);
        Assert.True(second.Row > first.Row);
        Assert.False(LabelGeometry.Conflicts(first, second));
    }

    [Fact]
    public void ChainEndInStackGroupDoesNotUseStaffAlongPhase()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate terminal = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.NotEqual(0, terminal.Phase);
        Assert.Equal(leader.AlongShift, terminal.AlongShift, 9);
        Assert.Equal(leader.Side, terminal.Side);
        Assert.True(terminal.Row > result.Placements[2]!.Row);
        Assert.True(terminal.Row > leader.Row);
    }

    [Fact]
    public void IsolatedTerminalWithCharCountStillMovesAlongStaff()
    {
        LayoutLabel label = Short(0, 0, 0, charCount: 2);
        LabelLayoutResult result = Run([label]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate chosen = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, chosen.Phase);
        Assert.True(Math.Abs(chosen.AlongShift) > 0);
    }

    [Fact]
    public void DifferentCharCountKeepsOppositeAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 3),
            Short(2, 8.7, 2, charCount: 2),
            Fit(3, 18, 10),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    [Fact]
    public void ObstacleOnFollowerRowUsesNextRowOrFallback()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2) with { RowPitch = 1.5 },
            Short(2, 8.7, 2, charCount: 2) with { RowPitch = 1.5 },
        ];
        LabelLayoutResult free = Run(chain);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(free.Placements[1]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(free.Placements[2]);
        LabelBox block = stacked.Box;
        IReadOnlyList<LabelBox> empty = [];
        LabelLayoutResult blocked = LabelBatchLayout.Run(chain, [empty, empty, [block]]);
        Assert.Equal(0, blocked.UnresolvedCount);
        LabelCandidate moved = Assert.IsType<LabelCandidate>(blocked.Placements[2]);
        Assert.False(moved.Box.Intersects(block));
        Assert.True(moved.Row != stacked.Row || Math.Abs(moved.AlongShift - stacked.AlongShift) > LabelLayoutConfig.GeometryToleranceFt);
        Assert.Equal(leader.Position, blocked.Placements[1]!.Position);
    }

    [Fact]
    public void BlockedStackLockFallsBackToTerminalStaffAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
        ];
        LabelLayoutResult free = Run(chain);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(free.Placements[1]);
        LabelRole terminalRole = LabelClassifier.Classify(chain)[2];
        var stackRole = new LabelRole(LabelKind.InnerShort, AlongEscape.None, terminalRole.AlongPreference, terminalRole.StackGroupId);
        LabelBox[] blocks =
        [
            .. LabelCandidates.Build(chain[2], stackRole)
                .Where(candidate =>
                    candidate.Side == leader.Side
                    && candidate.Row > leader.Row
                    && Math.Abs(candidate.AlongShift - leader.AlongShift) <= LabelLayoutConfig.GeometryToleranceFt)
                .Select(candidate => candidate.Box)
        ];
        Assert.NotEmpty(blocks);
        IReadOnlyList<LabelBox> empty = [];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [empty, empty, blocks]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate follower = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(LabelKind.TerminalShort, follower.Kind);
        Assert.Equal(0, follower.Phase);
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }

    private static LayoutLabel Fit(int id, double x, double length) =>
        Label(id, x, id, length, charCount: 0);

    private static LayoutLabel Short(int id, double x, int sequence, int charCount) =>
        Label(id, x, sequence, 0.7, charCount);

    private static LayoutLabel Label(int id, double x, int sequence, double length, int charCount) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: charCount);
}
