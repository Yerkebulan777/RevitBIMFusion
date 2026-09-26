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

    [Fact]
    public void MiddleGroupSplitsFromItsCenter()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 8, 0.7),
            Label(2, 2, 9, 0.7),
            Label(3, 3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongEscape.Negative, roles[1].AlongPreference);
        Assert.Equal(AlongEscape.Positive, roles[2].AlongPreference);
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    [Theory]
    [InlineData(20, 10, AlongEscape.Negative)]
    [InlineData(10, 20, AlongEscape.Positive)]
    public void LoneShortBetweenLongShiftsAlongTowardTheLongerNeighbor(double before, double after, AlongEscape expected)
    {
        double x = before * 0.5;
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, before),
            Label(1, 1, x + 0.35, 0.7),
            Label(2, 2, x + 0.7 + (after * 0.5), after),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, expected), roles[1]);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate lone = result.Placements[1]!;
        Assert.Equal(0, lone.Phase);
        Assert.Equal(0, lone.Row);
        Assert.Equal(expected == AlongEscape.Negative, lone.AlongShift < 0);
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
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MiddleOfOddGroupWithDifferentCharsLeavesTheChainCenter(bool groupInFirstHalf)
    {
        AlongEscape expected = groupInFirstHalf ? AlongEscape.Negative : AlongEscape.Positive;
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
        Assert.Equal(AlongEscape.Negative, roles[first].AlongPreference);
        Assert.Equal(expected, roles[first + 1].AlongPreference);
        Assert.Equal(AlongEscape.Positive, roles[first + 2].AlongPreference);
        Assert.All(roles, role => Assert.Equal(0, role.StackGroupId));
    }

    [Theory]
    [InlineData(2, 2, 3)]
    [InlineData(3, 2, 2)]
    public void MiddleOfOddGroupStacksWithTheSameCharNeighbor(int before, int middle, int after)
    {
        AlongEscape expected = before == middle ? AlongEscape.Negative : AlongEscape.Positive;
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
        int neighbor = expected == AlongEscape.Negative ? 1 : 3;
        Assert.True(roles[2].StackGroupId > 0);
        Assert.Equal(roles[neighbor].StackGroupId, roles[2].StackGroupId);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leader = result.Placements[neighbor]!;
        LabelCandidate stacked = result.Placements[2]!;
        Assert.Equal(leader.AlongShift, stacked.AlongShift, 9);
        Assert.True(stacked.Row > leader.Row);
    }

    private static LayoutLabel Label(int id, int sequence, double x, double length) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }
}
