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
    public void SameCharGroupAtChainEndStacksOnTheEdge()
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
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);
        Assert.Equal(LabelKind.RowShort, roles[1].Kind);
        Assert.Equal(LabelKind.RowShort, roles[2].Kind);
        Assert.Equal(LabelKind.LineShort, roles[3].Kind);
        Assert.Equal(AlongDirection.Positive, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
    }

    // Длинный · «300» · «300» край: CharCount ≥ 3 — Stackable без плотности, столбик/ёлочка к краю.
    [Fact]
    public void ThreeDigitEdgePairStacksWithoutDenseSpacing()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Label(1, 7.05, 1, 2.1, charCount: 3),
            Label(2, 9.15, 2, 2.1, charCount: 3),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
        Assert.True(Math.Abs(stacked.AlongShift - leader.AlongShift) <= chain[1].AlongPitch + LabelLayoutConfig.GeometryToleranceFt);
    }

    // Длинный · «300» · «300» · «300» край: CharCount≥3 в один Stackable-run; край на линии, выше — ёлочка.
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
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[2].Preferred);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.Equal(0, leader.Row);
        double pitch = chain[3].AlongPitch;
        for (int i = 1; i <= 2; i++)
        {
            LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[3 - i]);
            Assert.Equal(leader.Side, stacked.Side);
            Assert.True(Math.Abs(stacked.AlongShift - leader.AlongShift) <= pitch + LabelLayoutConfig.GeometryToleranceFt);
            Assert.Equal(i, stacked.Row);
        }
    }

    // Та же геометрия, CharCount==2: sparse двузначные всё ещё EdgeColumn/столбик (точное совпадение AlongShift).
    [Fact]
    public void SparseTwoDigitEdgePairStillStacksAsColumn()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Label(1, 7.05, 1, 2.1, charCount: 2),
            Label(2, 9.15, 2, 2.1, charCount: 2),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(0, leader.Row);
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
    }

    // Fit · «250» · «300» · Fit: общая колонка/ёлочка, без разъезда в разные концы.
    [Fact]
    public void MiddleThreeDigitPairStacksAsHerringbone()
    {
        LayoutLabel[] chain =
        [
            Fit(0, 0, 10),
            Label(1, 8, 1, 0.7, charCount: 3),
            Label(2, 9, 2, 0.7, charCount: 3),
            Fit(3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(roles[1].AlongPreference, roles[2].AlongPreference);
        Assert.True(roles[1].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate first = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate second = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(first.Side, second.Side);
        Assert.True(Math.Abs(first.AlongShift - second.AlongShift) <= chain[1].AlongPitch + LabelLayoutConfig.GeometryToleranceFt);
        Assert.True(Math.Abs(first.Row - second.Row) >= 1);
        Assert.False(first.AlongShift < 0 && second.AlongShift > 0);
        Assert.False(first.AlongShift > 0 && second.AlongShift < 0);
    }

    // Край цепочки «50» · «50» · «50» · «75» · длинный: по половинам третий «50» ушёл бы к длинному,
    // столбик у края забирает его; «75» с другим числом символов — по половинам.
    [Fact]
    public void EdgeColumnStopsAtDifferentCharCount()
    {
        LayoutLabel[] chain =
        [
            Short(0, 0, 0, charCount: 2),
            Short(1, 0.7, 1, charCount: 2),
            Short(2, 1.4, 2, charCount: 2),
            Short(3, 2.1, 3, charCount: 3),
            Fit(4, 8, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[2].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[3].Preferred);
        Assert.Equal(roles[0].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(0, roles[3].StackGroupId);
    }

    // Столбик у края — не выше MaxRows: следующие делятся по половинам.
    [Fact]
    public void EdgeColumnIsCappedAtMaxRows()
    {
        int count = LabelLayoutConfig.MaxRows + 3;
        LayoutLabel[] chain =
        [
            .. Enumerable.Range(0, count).Select(i => Short(i, i * 0.7, i, charCount: 2)),
            Fit(count, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[LabelLayoutConfig.MaxRows].Preferred);
        Assert.Equal(AlongDirection.Positive, roles[LabelLayoutConfig.MaxRows + 1].Preferred);

        // Длинный участок: следующие той же половины тоже к краю, но столбик — не выше рядов 0…MaxRows.
        int longCount = (2 * LabelLayoutConfig.MaxRows) + 6;
        LayoutLabel[] longChain =
        [
            .. Enumerable.Range(0, longCount).Select(i => Short(i, i * 0.7, i, charCount: 2)),
            Fit(longCount, 30, 10),
        ];
        LabelRole[] longRoles = LabelClassifier.Classify(longChain);
        Assert.All(
            longRoles.Where(role => role.StackGroupId > 0).GroupBy(role => role.StackGroupId),
            column => Assert.True(column.Count() <= LabelLayoutConfig.MaxRows + 1));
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
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.True(roles[0].StackGroupId > 0);
        Assert.Equal(roles[0].StackGroupId, roles[1].StackGroupId);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(AlongDirection.Negative, roles[2].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, leader.Row);
        Assert.True(leader.AlongShift < 0);
        for (int i = 1; i <= 2; i++)
        {
            LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[i]);
            Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
            Assert.Equal(leader.Side, stacked.Side);
            Assert.Equal(i, stacked.Row);
        }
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
        Assert.Equal(0, leader.Row);
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.Equal(leader.Side, stacked.Side);
        Assert.True(stacked.Row > leader.Row);
        Assert.Equal(leader.AlongShift, result.Placements[1]!.AlongShift, 9);
        Assert.True(result.Placements[1]!.Row > stacked.Row);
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
        LabelLayoutResult blocked = LabelBatchLayout.Run(chain, [empty, empty, [block], empty]);
        Assert.Equal(0, blocked.UnresolvedCount);
        LabelCandidate moved = Assert.IsType<LabelCandidate>(blocked.Placements[2]);
        Assert.False(moved.Frame.Intersects(block));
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
        LabelQuad[] blocks =
        [
            .. LabelCandidates.Build(chain[2], followerRole)
                .Where(candidate =>
                    candidate.Side == leader.Side
                    && candidate.Row > leader.Row
                    && Math.Abs(candidate.AlongShift - leader.AlongShift) <= LabelLayoutConfig.GeometryToleranceFt)
                .Select(candidate => candidate.Frame)
        ];
        Assert.NotEmpty(blocks);
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [empty, empty, blocks, empty]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[3]!.Row);
        Assert.Equal(leader.Position, result.Placements[3]!.Position);
        LabelCandidate follower = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate freeFollower = Assert.IsType<LabelCandidate>(free.Placements[2]);
        // Колонка на своей занята — ближняя обратная раньше дальнего сдвига на своей.
        Assert.True(follower.Side != freeFollower.Side
            || follower.Row != freeFollower.Row
            || Math.Abs(follower.AlongShift - freeFollower.AlongShift) > LabelLayoutConfig.GeometryToleranceFt);
    }

    // Origin ≠ DefaultPosition: после колонки ±pitch раньше тот, что ближе к засечке.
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
        LabelCandidate locked = LabelCandidates.Default(label);
        LabelCandidate[] herringbone = [.. LabelCandidates.HerringboneCandidates(label, locked, row: 1)];
        Assert.Equal(3, herringbone.Length);
        Assert.Equal(locked.AlongShift, herringbone[0].AlongShift, 9);
        double pitch = label.AlongPitch;
        Assert.Equal(locked.AlongShift + pitch, herringbone[1].AlongShift, 9);
        Assert.Equal(locked.AlongShift - pitch, herringbone[2].AlongShift, 9);
    }

    // Fit · «300» · «250» · «50» · «50» край: 50 заняли +вдоль; 300/250 — разные ряды (ёлочка/столбик), не один ряд вдоль.
    [Fact]
    public void ThreeDigitPairBlockedByEdgeFiftiesStacksInColumnNotAlong()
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

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate threeHundred = Assert.IsType<LabelCandidate>(result.Placements[1]);
        LabelCandidate twoFifty = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(threeHundred.Side, twoFifty.Side);
        Assert.True(Math.Abs(threeHundred.Row - twoFifty.Row) >= 1);
        Assert.True(Math.Abs(threeHundred.AlongShift - twoFifty.AlongShift) <= chain[1].AlongPitch + LabelLayoutConfig.GeometryToleranceFt);
        Assert.False(LabelGeometry.Conflicts(threeHundred, twoFifty));
        Assert.NotNull(result.Traces);
        Assert.Equal(2, result.Traces![1].SwappedWith);
        Assert.Equal(1, result.Traces[2].SwappedWith);
    }

    // Реальная цепочка 300, 250, 50, 50, 375: 375 занимает ряд 1 по ходу, и 50/50 уходят назад.
    // Нижний 50 должен получить ближний ряд, верхний — ряд выше, иначе выноски пересекаются.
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

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate lower = result.Placements[3]!;
        LabelCandidate upper = result.Placements[4]!;
        Assert.Equal(lower.Side, upper.Side);
        Assert.Equal(lower.AlongShift, upper.AlongShift, 6);
        Assert.Equal(lower.Row + 1, upper.Row);
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelQuad> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }

    private static LayoutLabel Fit(int id, double x, double length) =>
        Label(id, x, id, length, charCount: 0);

    private static LayoutLabel Short(int id, double x, int sequence, int charCount) =>
        Label(id, x, sequence, 0.7, charCount);

    private static LayoutLabel Label(int id, double x, int sequence, double length, int charCount) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c", CharCount: charCount);
}
