using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelAlongPreferenceTests
{
    [Fact]
    public void ClusteredPairPrefersNearestFitEvenIfTheOtherIsLonger()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 8),
            Label(1, 1, 6, 0.7),
            Label(2, 2, 18, 0.7),
            Label(3, 3, 28, 40),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(AlongEscape.Negative, roles[1].Preferred);
        Assert.Equal(AlongEscape.Positive, roles[2].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
        Assert.Equal(0, result.Placements[1]!.AgainstPreferred);
        Assert.Equal(0, result.Placements[2]!.AgainstPreferred);
    }

    [Fact]
    public void IsolatedShortPrefersLongerFitEvenIfFarther()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 8),
            Label(1, 1, 5, 0.7),
            Label(2, 2, 22, 30),
        ];
        Assert.Equal(AlongEscape.Positive, LabelClassifier.Classify(chain)[1].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift > 0);
        Assert.Equal(0, result.Placements[1]!.AgainstPreferred);
    }

    [Fact]
    public void IsolatedShortShiftsTowardLongerLeftFit()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 30),
            Label(1, 1, 18, 0.7),
            Label(2, 2, 24, 8),
        ];
        Assert.Equal(AlongEscape.Negative, LabelClassifier.Classify(chain)[1].Preferred);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.Equal(0, result.Placements[1]!.AgainstPreferred);
    }

    [Fact]
    public void ShortsBeforeFitKeepOutwardTerminalAndInnerTowardFit()
    {
        LayoutLabel[] chain =
        [
            Label(0, 0, 0, 0.7),
            Label(1, 1, 1, 0.7),
            Label(2, 2, 12, 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Positive), roles[1]);

        LabelLayoutResult result = Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.AlongShift < 0);
        Assert.True(result.Placements[1]!.AlongShift > 0);
    }

    private static LayoutLabel Label(int id, int sequence, double x, double length) =>
        new(id, 0, sequence, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c");

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelBox> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }
}
