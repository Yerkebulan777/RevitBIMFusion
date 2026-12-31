using AutoDimensionModule.Lines;
using AutoDimensionModule.TextLayout;
using Xunit;
using static AutoDimensionModule.Tests.LabelLayoutTestKit;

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
    public void SameCharGroupAtChainEndStacksOnTheEdge()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 2),
            Short(2, 8.7, 2, charCount: 2),
            Short(3, 9.4, 3, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(AlongDirection.Negative, roles[1].LineDirections);
        Assert.Equal(AlongDirection.None, roles[1].Directions);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(LabelKind.EdgeShort, roles[3].Kind);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(0, roles[3].StackGroupId);
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
    }

    [Fact]
    public void ThreeDigitEdgePairStacksWithoutDenseSpacing()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10) with { Sequence = -1 },
            Label(1, 7.05, 1, 2.1, charCount: 3),
            Label(2, 9.15, 2, 2.1, charCount: 3),
            Label(3, 5, 0, 0.7, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(0, roles[3].StackGroupId);
        Assert.Equal(AlongDirection.Negative, roles[3].LineDirections);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, leader.Row);
        // Следующий короткий сегмент в ±3H от пробы встаёт столбиком над сдвинутым краем цепи.
        Assert.Equal(leader.Position.X, stacked.Position.X, 9);
        Assert.Equal(leader.Row + 1, stacked.Row);
        Assert.Equal(leader.Side, stacked.Side);
    }

    [Fact]
    public void SparseThreeDigitGroupAtChainEdgeStacks()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Label(1, 7.05, 1, 2.1, charCount: 3),
            Label(2, 9.15, 2, 2.1, charCount: 3),
            Label(3, 11.25, 3, 2.1, charCount: 3),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(0, roles[3].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.Equal(0, leader.Row);
        Assert.Equal(0, result.Placements[1]!.Row);
        Assert.True(result.Placements[1]!.AlongShift < 0);

        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.Equal(leader.Position.X, stacked.Position.X, 9);
        Assert.Equal(1, stacked.Row);
    }

    [Fact]
    public void StackMaxAlongDistanceIsThreeTimesHeight()
    {
        Assert.Equal(3, LabelLayoutConfig.StackMaxAlongDistance(1));
        Assert.Equal(6, LabelLayoutConfig.StackMaxAlongDistance(2));
        Assert.Equal(9, LabelLayoutConfig.StackMaxAlongDistance(3));
    }

    [Fact]
    public void SparseTwoDigitEdgePairStillStacksAsColumn()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10) with { Sequence = -1 },
            Label(1, 7.05, 1, 2.1, charCount: 2),
            Label(2, 9.15, 2, 2.1, charCount: 2),
            Label(3, 5, 0, 0.7, charCount: 3),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(0, roles[3].StackGroupId);
        Assert.Equal(AlongDirection.Negative, roles[3].LineDirections);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, leader.Row);
        Assert.Equal(leader.Position.X, stacked.Position.X, 9);
        Assert.Equal(leader.Row + 1, stacked.Row);
        Assert.Equal(leader.Side, stacked.Side);
    }

    [Fact]
    public void MiddleThreeDigitPairSplitsTowardLongNeighbors()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Label(1, 8, 1, 0.7, charCount: 3),
            Label(2, 9, 2, 0.7, charCount: 3),
            Fit(3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate first = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate second = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.True(first.AlongShift < 0);
        Assert.True(second.AlongShift > 0);
    }

    [Fact]
    public void EdgeColumnDoesNotStopAtDifferentCharCount()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Short(1, 0.7, 1, charCount: 2),
            Short(2, 1.4, 2, charCount: 3),
            Short(3, 2.1, 3, charCount: 2),
            Short(4, 2.8, 4, charCount: 2),
            Fit(5, 8, 10),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.EdgeShort, roles[0].Kind);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(LabelKind.RowShort, roles[3].Kind);
        Assert.Equal(LabelKind.RowShort, roles[4].Kind);
        Assert.Equal(AlongDirection.Negative, roles[1].Preferred);
        Assert.Equal(AlongDirection.Negative, roles[2].Preferred);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
    }

    [Fact]
    public void EdgeColumnIsCappedAtMaxRows()
    {
        int count = LabelLayoutConfig.MaxRows + 3;
        LayoutLabel[] chain =
        [
            .. Enumerable.Range(0, count).Select(i => Short(i, i * 0.7, i, charCount: 2)),
            Fit(count, 20, 10),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.All(result.Placements, p => Assert.InRange(p!.Row, 0, LabelLayoutConfig.MaxRows));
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
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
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
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.EdgeShort, roles[0].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[1].Kind);
        Assert.Equal(LabelKind.EdgeShort, roles[2].Kind);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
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
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.EdgeShort, roles[0].Kind);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(0, roles[0].StackGroupId);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        Assert.Equal(AlongDirection.Positive, roles[2].LineDirections);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, leader.Row);
        Assert.True(leader.AlongShift < 0);
        Assert.Equal(0, result.Placements[2]!.Row);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(leader.Position.X, stacked.Position.X, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.Equal(1, stacked.Row);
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
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.All(roles, role => Assert.Equal(0, role.StackGroupId));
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
        chain = [.. chain.Select(label => label with { Width = 2.5 })];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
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
        Assert.Equal(startLeader.Position.X, startStacked.Position.X, 9);
        Assert.Equal(endLeader.Position.X, endStacked.Position.X, 9);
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
        Assert.Equal(0, leader.Row);
        Assert.Equal(leader.Position.X, stacked.Position.X, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.Equal(0, result.Placements[1]!.Row);
    }

    [Fact]
    public void ObstacleOnFollowerRowUsesNextRowOrFallback()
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
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(free.Placements[2]);
        LabelQuad block = stacked.Frame;
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult blocked = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, [block], empty]);
        Assert.Equal(0, blocked.UnresolvedCount);
        LabelCandidate moved = Assert.IsType<LabelCandidate>(blocked.Placements[2]);
        Assert.False(moved.Frame.Intersects(block));
        Assert.True(moved.Row != stacked.Row || Math.Abs(moved.AlongShift - stacked.AlongShift) > LabelLayoutConfig.GeometryTolerance);
        Assert.Equal(leader.Position, blocked.Placements[3]!.Position);
    }

    [Fact]
    public void BlockedEdgeColumnFallsBackWhenColumnBlocked()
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
        LabelCandidate anchor = leader with { AlongShift = (leader.Position - chain[2].DefaultPosition).Dot(chain[2].Along) };
        LabelQuad[] blocks = [.. Enumerable.Range(1, LabelLayoutConfig.MaxRows)
            .Select(row => LabelCandidates.CreateColumnCandidate(chain[2], anchor, row).Frame)];
        Assert.NotEmpty(blocks);
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, blocks, empty]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[2]);
        Assert.Equal(leader.Position, result.Placements[3]!.Position);
    }

    [Fact]
    public void LowerRowColumnStaysInsideMaxFiveRows()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Short(1, 8, 1, charCount: 3),
            Short(2, 8.7, 2, charCount: 3),
            Short(3, 9.4, 3, charCount: 3),
            Short(4, 10.1, 4, charCount: 3),
            Short(5, 10.8, 5, charCount: 3),
            Short(6, 11.5, 6, charCount: 3),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.All(result.Placements, p => Assert.InRange(p!.Row, 0, LabelLayoutConfig.MaxRows));
        AssertClear(result);
    }

    [Fact]
    public void BlockedEdgeColumnKeepsNeighborUnresolved()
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
        IReadOnlyList<LabelQuad> blocks = [LabelQuad.FromBox(new XyBox(-100, -100, 100, 100))];
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, blocks, empty]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(leader.Position, result.Placements[3]!.Position);
        Assert.Null(result.Placements[2]);
    }

    [Fact]
    public void HerringbonePrefersAlongStepTowardDisplacedOrigin()
    {
        var label = new LayoutLabel(
            0, 0, 0, 0.7,
            Origin: new LabelPoint(5, 0),
            DefaultPosition: new LabelPoint(0, 0),
            Along: new LabelPoint(1, 0),
            Normal: new LabelPoint(0, 1),
            Width: 3,
            Height: 1,
            ChainKey: "c",
            CharCount: 3);
        LabelCandidate locked = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate[] herringbone = [.. LabelCandidates.EnumerateHerringboneCandidates(label, locked, row: 1)];
        Assert.Equal(3, herringbone.Length);
        Assert.Equal(locked.AlongShift, herringbone[0].AlongShift, 9);
        double pitch = label.AlongPitch;
        Assert.Equal(locked.AlongShift + pitch, herringbone[1].AlongShift, 9);
        Assert.Equal(locked.AlongShift - pitch, herringbone[2].AlongShift, 9);
    }

    [Fact]
    public void StackLadderIsColumnPhaseThenHerringboneRows()
    {
        var label = new LayoutLabel(
            0, 0, 0, 0.7,
            Origin: new LabelPoint(5, 0),
            DefaultPosition: new LabelPoint(0, 0),
            Along: new LabelPoint(1, 0),
            Normal: new LabelPoint(0, 1),
            Width: 3,
            Height: 1,
            ChainKey: "c",
            CharCount: 3);
        LabelCandidate anchor = LabelCandidates.RebaseCandidate(
            label, LabelCandidates.CreateDefaultCandidate(label), label.DefaultPosition + new LabelPoint(1.2, 0));

        (LabelCandidate Candidate, bool IsColumn)[] ladder = [.. LabelCandidates.EnumerateStackLadder(label, anchor, 1, 2)];
        Assert.Equal(6, ladder.Length);
        Assert.Equal([true, true, false, false, false, false], ladder.Select(static item => item.IsColumn));
        Assert.Equal([1, 2, 1, 1, 2, 2], ladder.Select(static item => item.Candidate.Row));
        double pitch = label.AlongPitch;
        Assert.Equal([1.2, 1.2, 1.2 + pitch, 1.2 - pitch, 1.2 + pitch, 1.2 - pitch], [.. ladder.Select(static item => item.Candidate.AlongShift)]);

        // Один ряд — та же тройка, что у ступени ёлочки: столбик на сдвиге, потом ±pitch.
        LabelCandidate[] row = [.. LabelCandidates.EnumerateStackLadder(label, anchor, 1, 1).Select(static item => item.Candidate)];
        LabelCandidate[] step = [.. LabelCandidates.EnumerateHerringboneCandidates(label, anchor, 1)];
        Assert.Equal(step.Select(static candidate => candidate.CandidateKey), row.Select(static candidate => candidate.CandidateKey));

        // Нулевой сдвиг якоря: фазы столбиков нет, остаются только шаги ёлочки.
        LabelCandidate zero = LabelCandidates.CreateDefaultCandidate(label);
        (LabelCandidate Candidate, bool IsColumn)[] plain = [.. LabelCandidates.EnumerateStackLadder(label, zero, 1, 2)];
        Assert.Equal(4, plain.Length);
        Assert.DoesNotContain(plain, static item => item.IsColumn);
    }

    [Fact]
    public void ThreeDigitPairTowardFitStacksApartFromEdgeFifties()
    {
        double[] lengths = [10, 0.984, 0.820, 0.164, 0.164];
        int[] chars = [0, 3, 3, 2, 2];
        var chain = new LayoutLabel[lengths.Length];
        double x = 0;
        for (int i = 0; i < chain.Length; i++)
        {
            double middle = x + (lengths[i] / 2);
            x += lengths[i];
            chain[i] = new LayoutLabel(
                i, 0, i, lengths[i],
                new LabelPoint(middle, 0), new LabelPoint(middle, 0),
                new LabelPoint(1, 0), new LabelPoint(0, 1),
                chars[i] == 2 ? 2 : 3, 1, ChainKey: "c", CharCount: chars[i]);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[2].AlongPreference);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate threeHundred = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate twoFifty = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.True(threeHundred.AlongShift < 0);
        Assert.Equal(threeHundred.Side, twoFifty.Side);
        Assert.True(Math.Abs(threeHundred.Row - twoFifty.Row) >= 1);
        Assert.False(LabelGeometry.Conflicts(threeHundred, twoFifty));
    }

    [Fact]
    public void SameCharPairBlockedAheadStacksAgainstTheGroupDirection()
    {
        double[] lengths = [10, 1.9, 1.6, 0.3, 0.3, 2.4, 10];
        int[] chars = [0, 3, 3, 2, 2, 3, 0];
        var chain = new LayoutLabel[lengths.Length];
        double x = 0;
        for (int i = 0; i < chain.Length; i++)
        {
            double middle = x + (lengths[i] / 2);
            x += lengths[i];
            chain[i] = new LayoutLabel(i, 0, i, lengths[i], new LabelPoint(middle, 0), new LabelPoint(middle, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), chars[i] == 2 ? 2 : 3, 1, ChainKey: "c", CharCount: chars[i]);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        LabelQuad[] blocks = [.. LabelCandidates.BuildCandidates(chain[4], roles[4])
            .Where(candidate => candidate.AlongShift > 0)
            .Select(candidate => candidate.Frame)];
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, empty, empty, blocks, empty, empty]);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate lower = result.Placements[3]!;
        LabelCandidate upper = result.Placements[4]!;
        Assert.Equal(result.Placements[1]!.Position.X, upper.Position.X, 9);
        Assert.True(upper.AlongShift < 0);
        Assert.True(upper.Row >= lower.Row);
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }

    [Fact]
    public void ThreeLabelsAtChainEdgeStackWhenWithinLimit()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10) with { Sequence = 0 },
            Label(1, 10.4, 1, 0.8, charCount: 3),
            Label(2, 11.2, 2, 0.8, charCount: 3),
            Label(3, 12.0, 3, 0.8, charCount: 3),
            Label(4, 12.8, 4, 0.8, charCount: 3),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[4]);
        LabelCandidate mid = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate top = Assert.IsType<LabelCandidate>(result.Placements[2]);
        // Обе стороны вдоль пробуются до следующего ряда, поэтому колонка в одном X не обязательна:
        // главное, что три подписи размещены близко (ряды не выше 2) и не пересекаются.
        Assert.All(new[] { leader, mid, top }, placement => Assert.InRange(placement.Row, 0, 2));
        AssertClear(result);
    }

    [Fact]
    public void LabelExceedingMaxAlongShiftDoesNotJoinEdgeColumn()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10) with { Sequence = 0 },
            Label(1, 10.5, 1, 1.0, charCount: 3),
            Label(2, 14.5, 2, 1.0, charCount: 3),
            Label(3, 16.5, 3, 1.0, charCount: 3),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate mid = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate far = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(leader.Position.X, mid.Position.X, 9);
        Assert.NotEqual(leader.Position.X, far.Position.X);
        Assert.True(Math.Abs(far.AlongShift) <= 3.0 + 1e-9); // первый шаг = W = 3
    }

    private static LayoutLabel Fit(int id, double x, double length) =>
        Label(id, x, id, length, charCount: 0);

    // Обратная сторона свободна только с ряда 4, а он там запрещён: такое место не должно отменять обмен.
    [Fact]
    public void ForbiddenOppositeRowDoesNotBlockColumnSwap()
    {
        LayoutLabel[] labels =
        [
            Label(0, 0.25, 0, 0.5, 3), Label(1, 0.75, 1, 0.5, 3), Label(2, 1.25, 2, 0.5, 3),
            Label(3, 1.625, 3, 0.25, 3), Label(4, 4.75, 4, 6, 3),
        ];
        IReadOnlyList<LabelQuad> walls = [LabelQuad.FromBox(new XyBox(-2.3, -5, 8.8, -1.1))];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, [.. labels.Select(_ => walls)]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelLayoutTestKit.AssertClear(result);
        Assert.Equal((1, 2), (result.Placements[1]!.Row, result.Placements[2]!.Row));
        Assert.Equal(2, result.Traces![1].SwappedWith);
    }

    private static LayoutLabel Short(int id, double x, int sequence, int charCount) =>
        Label(id, x, sequence, 0.7, charCount);

    private static LayoutLabel Label(int id, double x, int sequence, double length, int charCount) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: charCount);
}
