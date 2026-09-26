using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelStackColumnTests
{
    [Theory]
    [InlineData(null, null, null, null, 0, false)]
    [InlineData("", null, null, null, 0, false)]
    [InlineData("50", null, null, null, 2, false)]
    [InlineData("250", null, null, null, 3, false)]
    [InlineData("50", "", "", "", 2, false)]
    [InlineData("50", "~", null, null, 3, false)]
    [InlineData("50", null, " мм", null, 5, false)]
    [InlineData("50", null, null, "ВАР", 3, true)]
    [InlineData("1200", null, null, "5", 1, true)]
    [InlineData("50", "A", "B", "EQ", 4, true)]
    [InlineData(null, "A", "B", null, 0, false)]
    public void VisibleTextAddsOnlyPresentPrefixSuffixOverride(string? value, string? prefix, string? suffix, string? valueOverride, int count, bool overridden)
    {
        VisibleText text = LabelLayoutConfig.ReadVisibleText(value, prefix, suffix, valueOverride);
        Assert.Equal(new VisibleText(count, overridden), text);
        Assert.Equal(count == 0, text.IsEmpty);
    }

    [Fact]
    public void MiddleOfSameCharGroupStacksAwayFromTheChainCenter()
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
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.True(roles[2].StackGroupId > 0);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(LabelKind.LineShort, roles[3].Kind);
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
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
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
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
    public void AllShortChainDoesNotStackAcrossTheMiddle()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Short(1, 0.7, 1, charCount: 2),
            Short(2, 1.4, 2, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Phase);
        Assert.True(result.Placements[0]!.AlongShift < 0);
    }

    [Fact]
    public void ChainStartAnchorsTheColumnOfItsGroup()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Short(1, 0.7, 1, charCount: 2),
            Short(2, 1.4, 2, charCount: 2),
            Fit(3, 8, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.True(roles[0].StackGroupId > 0);
        Assert.Equal(roles[0].StackGroupId, roles[1].StackGroupId);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[0]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, leader.Phase);
        Assert.Equal(0, leader.Row);
        Assert.True(leader.AlongShift < 0);
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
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
    public void EachHalfOfAMiddleGroupStacksOnItsOwnColumn()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
            Short(4, 10.1, 4, charCount: 2),
            Fit(5, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[3].StackGroupId, roles[4].StackGroupId);
        Assert.NotEqual(roles[1].StackGroupId, roles[3].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate startLeader = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate startStacked = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate endStacked = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate endLeader = Assert.IsType<LabelCandidate>(result.Placements[4]);
        Assert.True(startLeader.AlongShift < 0);
        Assert.True(endLeader.AlongShift > 0);
        Assert.Equal(startLeader.AlongShift, startStacked.AlongShift, 9);
        Assert.Equal(endLeader.AlongShift, endStacked.AlongShift, 9);
        Assert.True(startStacked.Row > startLeader.Row);
        Assert.True(endStacked.Row > endLeader.Row);
        Assert.False(LabelGeometry.Conflicts(startStacked, endStacked));
    }

    [Fact]
    public void ChainEndAnchorsTheColumnOnTheDimensionLine()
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
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, leader.Phase);
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
        Assert.True(result.Placements[1]!.AlongShift < 0);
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
    public void EarlierShortFallsBackWhenTheEndSideIsTaken()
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
            Short(3, 9.4, 3, charCount: 2) with { RowPitch = 1.5 },
        ];
        LabelLayoutResult free = Run(chain);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(free.Placements[3]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(free.Placements[2]);
        LabelBox block = stacked.Box;
        IReadOnlyList<LabelBox> empty = [];
        LabelLayoutResult blocked = LabelBatchLayout.Run(chain, [empty, empty, [block], empty]);
        Assert.Equal(0, blocked.UnresolvedCount);
        LabelCandidate moved = Assert.IsType<LabelCandidate>(blocked.Placements[2]);
        Assert.False(moved.Box.Intersects(block));
        Assert.True(moved.Row != stacked.Row || Math.Abs(moved.AlongShift - stacked.AlongShift) > LabelLayoutConfig.GeometryToleranceFt);
        Assert.Equal(leader.Position, blocked.Placements[3]!.Position);
    }

    [Fact]
    public void BlockedStackLockFallsBackToTerminalStaffAlong()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelLayoutResult free = Run(chain);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(free.Placements[3]);
        LabelRole followerRole = LabelClassifier.Classify(chain)[2];
        LabelBox[] blocks =
        [
            .. LabelCandidates.Build(chain[2], followerRole)
                .Where(candidate =>
                    candidate.Side == leader.Side
                    && candidate.Row > leader.Row
                    && Math.Abs(candidate.AlongShift - leader.AlongShift) <= LabelLayoutConfig.GeometryToleranceFt)
                .Select(candidate => candidate.Box)
        ];
        Assert.NotEmpty(blocks);
        IReadOnlyList<LabelBox> empty = [];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [empty, empty, blocks, empty]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[3]!.Phase);
        Assert.Equal(leader.Position, result.Placements[3]!.Position);
        LabelCandidate follower = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.True(follower.Row != free.Placements[2]!.Row || Math.Abs(follower.AlongShift - leader.AlongShift) > LabelLayoutConfig.GeometryToleranceFt);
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
