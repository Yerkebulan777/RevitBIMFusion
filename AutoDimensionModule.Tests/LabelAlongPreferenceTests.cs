using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelAlongPreferenceTests
{
    [Fact]
    public void ShortsNextToTheChainStartShiftTowardTheStart()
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
        Assert.True(result.Placements[1]!.AlongShift < 0);
    }

    [Fact]
    public void MiddleGroupShiftsTowardTheEnd()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 10),
            Label(1, 1, 8, 0.7),
            Label(2, 2, 9, 0.7),
            Label(3, 3, 20, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongEscape.Positive, roles[1].AlongPreference);
        Assert.Equal(AlongEscape.Positive, roles[2].AlongPreference);
        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    private static LayoutLabel Label(int id, int sequence, double x, double length) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }
}
