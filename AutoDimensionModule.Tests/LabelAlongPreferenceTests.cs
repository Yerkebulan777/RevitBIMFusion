using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelAlongPreferenceTests
{
    [Fact]
    public void GroupAtTheChainStartSplitsFromItsCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 0.7),
            Label(1, 1, 1, 0.7),
            Label(2, 2, 12, 10),
        ];
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    // Разные CharCount — не Stackable, половины разъезжаются от центра группы.
    [Fact]
    public void MiddleGroupSplitsFromItsCenterWhenCharsDiffer()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 8, 0.7) with { CharCount = 2 },
            Label(2, 2, 9, 0.7) with { CharCount = 3 },
            Label(3, 3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        Assert.True(result.Placements[1]!.Row >= 1);
        Assert.True(result.Placements[2]!.Row >= 1);
    }

    // Одинаковые CharCount ≥ 3 между длинными — половины: концы группы к соседним Fit.
    [Fact]
    public void MiddleSameCharThreeDigitPairSplitsTowardLongNeighbors()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 8, 0.7) with { CharCount = 3 },
            Label(2, 2, 9, 0.7) with { CharCount = 3 },
            Label(3, 3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(0, roles[1].StackGroupId);
        Assert.Equal(0, roles[2].StackGroupId);
    }

    // Fit · 250 · 295 · 2750 · 305 · 250 · 320 · Fit — концы коротких рядов к 2750.
    // Вне помещения раньше половины тянули оба конца к центру ряда (Roomless → AwayFromChainCenter).
    [Fact]
    public void ShortGroupEndsNextToLongShiftTowardThatLong()
    {
        LayoutLabel[] chain = RoomlessShortsAroundLong();
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(AlongDirection.Negative, roles[4].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[6].AlongPreference);
    }

    [Fact]
    public void ShortGroupEndsNextToLongPlaceTowardThatLongWhenRoomless()
    {
        LabelLayoutResult result = Run(RoomlessShortsAroundLong());
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        Assert.True(result.Placements[4]!.AlongShift < 0);
    }

    // Roomless-группа из 3: середина — OddMiddleToward (к соседу с тем же CharCount), не AwayFromChainCenter.
    [Fact]
    public void RoomlessOddMiddleStacksWithSameCharNeighbor()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Roomless(Label(1, 1, 8, 0.7) with { CharCount = 3 }),
            Roomless(Label(2, 2, 8.7, 0.7) with { CharCount = 2 }),
            Roomless(Label(3, 3, 9.4, 0.7) with { CharCount = 2 }),
            Label(4, 4, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[3].AlongPreference);
        Assert.True(roles[2].StackGroupId > 0);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);
    }

    [Theory]
    [InlineData(20, 10, false)]
    [InlineData(10, 20, true)]
    public void LoneShortBetweenLongShiftsAlongTowardTheLongerNeighbor(double before, double after, bool towardPositive)
    {
        AlongDirection expected = towardPositive ? AlongDirection.Positive : AlongDirection.Negative;
        double x = before * 0.5;
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, before),
            Label(1, 1, x + 0.35, 0.7),
            Label(2, 2, x + 0.7 + (after * 0.5), after),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Both, expected), roles[1]);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate lone = result.Placements[1]!;
        Assert.Equal(0, lone.Row);
        Assert.Equal(expected == AlongDirection.Negative, lone.AlongShift < 0);
    }

    [Fact]
    public void LoneShortBetweenEqualLongLeavesTheChainCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 5.35, 0.7),
            Label(2, 2, 10.7, 10),
            Label(3, 3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.LineShort, AlongDirection.Both, AlongDirection.Negative), roles[1]);
    }

    // Одиночный у x = 10,35, к более длинному (←). Рамка 3, шаги вдоль: 3; 4,5; …
    // ← шаг 1 — [5,85; 8,85], ← шаг 2 — [4,35; 7,35]; → шаг 1 — [11,85; 14,85], → шаг 2 — [13,35; 16,35].
    [Fact]
    public void LoneShortBlockedTowardTheLongerTakesTheNearerOppositeStep()
    {
        LabelCandidate lone = RunLone(new XyBox(7.5, 0.4, 8.5, 0.6));
        Assert.Equal(0, lone.Row);
        Assert.Equal(1, lone.Step);
        Assert.True(lone.AlongShift > 0);
    }

    [Fact]
    public void LoneShortEqualFreeStepsKeepTheLongerSide()
    {
        LabelCandidate lone = RunLone(new XyBox(7.5, 0.4, 8.5, 0.6), new XyBox(12, 0.4, 13, 0.6));
        Assert.Equal(0, lone.Row);
        Assert.Equal(2, lone.Step);
        Assert.True(lone.AlongShift < 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MiddleOfOddGroupWithDifferentCharsLeavesTheChainCenter(bool groupInFirstHalf)
    {
        AlongDirection expected = groupInFirstHalf ? AlongDirection.Negative : AlongDirection.Positive;
        int first = groupInFirstHalf ? 1 : 3;
        var chain = new List<LayoutLabel>();
        for (int sequence = 0; sequence < 7; sequence++)
        {
            bool inGroup = sequence >= first && sequence < first + 3;
            chain.Add(inGroup
                ? Label(sequence, sequence, (sequence * 12) + 4, 0.7) with { CharCount = sequence - first + 2 }
                : Label(sequence, sequence, sequence * 12, 10));
        }

        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Negative, roles[first].AlongPreference);
        Assert.Equal(expected, roles[first + 1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[first + 2].AlongPreference);
        Assert.All(roles, role => Assert.Equal(0, role.StackGroupId));
    }

    [Theory]
    [InlineData(2, 2, 3)]
    [InlineData(3, 2, 2)]
    public void MiddleOfOddGroupStacksWithTheSameCharNeighbor(int before, int middle, int after)
    {
        AlongDirection expected = before == middle ? AlongDirection.Negative : AlongDirection.Positive;
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 8, 0.7) with { CharCount = before },
            Label(2, 2, 8.7, 0.7) with { CharCount = middle },
            Label(3, 3, 9.4, 0.7) with { CharCount = after },
            Label(4, 4, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(expected, roles[2].AlongPreference);
        int neighbor = expected == AlongDirection.Negative ? 1 : 3;
        Assert.True(roles[2].StackGroupId > 0);
        Assert.Equal(roles[neighbor].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = result.Placements[neighbor]!;
        LabelCandidate stacked = result.Placements[2]!;
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.True(stacked.Row > leader.Row);
    }

    // Длинный · «300» · «250» · «50» · край: «300» к длинному (половины), средний — к краю; «50» на краю.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OddGroupAtChainEdgeSendsFitNeighborTowardFit(bool groupAtEnd)
    {
        (double Length, int Chars)[] segments = [(10, 0), (0.9, 3), (0.75, 3), (0.15, 2)];
        if (!groupAtEnd)
        {
            Array.Reverse(segments);
        }

        var chain = new LayoutLabel[segments.Length];
        double start = 0;
        for (int i = 0; i < segments.Length; i++)
        {
            (double length, int chars) = segments[i];
            chain[i] = Label(i, i, start + (length * 0.5), length) with { CharCount = chars };
            start += length;
        }

        int towardFit = groupAtEnd ? 1 : 2;
        int middle = groupAtEnd ? 2 : 1;
        LabelRole[] roles = LabelClassifier.Classify(chain);
        AlongDirection toFit = groupAtEnd ? AlongDirection.Negative : AlongDirection.Positive;
        AlongDirection toEdge = groupAtEnd ? AlongDirection.Positive : AlongDirection.Negative;
        Assert.Equal(toFit, roles[towardFit].AlongPreference);
        Assert.Equal(toEdge, roles[middle].AlongPreference);
        Assert.Equal(LabelKind.LineShort, roles[groupAtEnd ? 3 : 0].Kind);
        Assert.Equal(0, roles[towardFit].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(groupAtEnd, result.Placements[towardFit]!.AlongShift < 0);
    }

    // «2750» · «175» · «175» · «200» · край цепочки: по три символа и плотно — оба «175» встают столбиком над краевым «200».
    [Fact]
    public void SameCharGroupStacksOverTheChainEdge()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 5, 10),
            Label(1, 1, 10.35, 0.7) with { CharCount = 3 },
            Label(2, 2, 11.05, 0.7) with { CharCount = 3 },
            Label(3, 3, 11.8, 0.8) with { CharCount = 3 },
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongDirection.Positive, roles[1].AlongPreference);
        Assert.Equal(AlongDirection.Positive, roles[2].AlongPreference);
        Assert.True(roles[3].StackGroupId > 0);
        Assert.Equal(roles[1].StackGroupId, roles[2].StackGroupId);
        Assert.Equal(roles[2].StackGroupId, roles[3].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = result.Placements[3]!;
        Assert.Equal(0, leader.Row);
        for (int row = 1; row <= 2; row++)
        {
            LabelCandidate stacked = result.Placements[3 - row]!;
            Assert.Equal(leader.Side, stacked.Side);
            // Свободная колонка — сначала locked, не уход к |shift|→0.
            Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
            Assert.Equal(row, stacked.Row);
        }
    }

    private static LayoutLabel Label(int id, int sequence, double x, double length) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");

    private static LayoutLabel Roomless(LayoutLabel label) => label with { StaysInRoom = null };

    private static LayoutLabel[] RoomlessShortsAroundLong() =>
    [
        Label(0, 0, 0, 10),
        Roomless(Label(1, 1, 8, 0.7) with { CharCount = 3 }),
        Roomless(Label(2, 2, 8.7, 0.7) with { CharCount = 3 }),
        Label(3, 3, 14, 10),
        Roomless(Label(4, 4, 19.3, 0.7) with { CharCount = 3 }),
        Roomless(Label(5, 5, 20, 0.7) with { CharCount = 3 }),
        Roomless(Label(6, 6, 20.7, 0.7) with { CharCount = 3 }),
        Label(7, 7, 30, 10),
    ];

    private static LabelCandidate RunLone(params XyBox[] obstacles)
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 20),
            Label(1, 1, 10.35, 0.7),
            Label(2, 2, 18.7, 16),
        ];
        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.Run(chain, [empty, [.. obstacles.Select(LabelQuad.FromBox)], empty]);
        Assert.Equal(0, result.UnresolvedCount);
        return result.Placements[1]!;
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelQuad> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }
}
