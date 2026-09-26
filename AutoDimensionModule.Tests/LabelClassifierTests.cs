using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelClassifierTests
{
    [Fact]
    public void EqualityToFitThresholdIsLong()
    {
        LayoutLabel equal = Label(0, length: 3, width: 3);
        LayoutLabel shorter = Label(1, length: 2.999, width: 3);
        Assert.True(LabelClassifier.IsFit(equal));
        Assert.False(LabelClassifier.IsFit(shorter));
        Assert.Equal(LabelKind.Fit, LabelClassifier.Classify([equal])[0].Kind);
        Assert.Equal(LabelKind.TerminalShort, LabelClassifier.Classify([shorter])[0].Kind);
    }

    [Fact]
    public void SingleShortAllowsBothAlongEscapes()
    {
        LabelRole role = LabelClassifier.Classify([Label(0, length: 1)])[0];
        Assert.Equal(LabelKind.TerminalShort, role.Kind);
        Assert.Equal(AlongEscape.Both, role.Escape);
    }

    [Fact]
    public void GroupsSplitFromTheirCenterAndChainEndsGoOutward()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 10),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Positive), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.Fit, AlongEscape.None), roles[2]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Negative), roles[3]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[4]);
    }

    [Fact]
    public void AllShortChainSplitsAtTheMiddle()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Negative), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Positive), roles[2]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Positive), roles[3]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[4]);
    }

    private static LayoutLabel Label(int id, double length, double width = 3, int sequence = 0, double x = double.NaN) =>
        Label(id, chainId: 0, sequence, length, width, x);

    private static LayoutLabel Label(int id, int chainId, int sequence, double length, double width = 3, double x = double.NaN)
    {
        var origin = new LabelPoint(double.IsNaN(x) ? sequence : x, 0);
        return new LayoutLabel(id, chainId, sequence, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), width, 1);
    }
}
