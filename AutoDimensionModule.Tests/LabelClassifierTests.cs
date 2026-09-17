using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelClassifierTests
{
    [Fact]
    public void EqualityToFitThresholdIsLong()
    {
        LayoutLabel equal = Label(0, length: 3.5, width: 3, fitClearance: 0.5);
        LayoutLabel shorter = Label(1, length: 3.499, width: 3, fitClearance: 0.5);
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
    public void ShortsAtChainEndsEscapeOutward()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 1),
            Label(1, sequence: 1, length: 10),
            Label(2, sequence: 2, length: 1),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[0]);
        Assert.Equal(new LabelRole(LabelKind.Fit, AlongEscape.None), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[2]);
    }

    [Fact]
    public void LongShortShortLongAreMirrorTerminals()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 10),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
            Label(3, sequence: 3, length: 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(LabelKind.Fit, roles[0].Kind);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[2]);
        Assert.Equal(LabelKind.Fit, roles[3].Kind);
    }

    [Fact]
    public void InteriorShortRunHasInnerShortBetweenTerminals()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 10),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 1),
            Label(3, sequence: 3, length: 1),
            Label(4, sequence: 4, length: 10),
        ];
        LabelRole[] roles = LabelClassifier.Classify(chain);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative), roles[1]);
        Assert.Equal(new LabelRole(LabelKind.InnerShort, AlongEscape.None), roles[2]);
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive), roles[3]);
    }

    [Fact]
    public void IsolatedInteriorShortAllowsBothEscapes()
    {
        LayoutLabel[] chain =
        [
            Label(0, sequence: 0, length: 10),
            Label(1, sequence: 1, length: 1),
            Label(2, sequence: 2, length: 10),
        ];
        Assert.Equal(new LabelRole(LabelKind.TerminalShort, AlongEscape.Both), LabelClassifier.Classify(chain)[1]);
    }

    [Fact]
    public void LongSeparatesShortGroups()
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
        Assert.Equal(AlongEscape.Negative, roles[0].Escape);
        Assert.Equal(AlongEscape.Positive, roles[1].Escape);
        Assert.Equal(AlongEscape.Negative, roles[3].Escape);
        Assert.Equal(AlongEscape.Positive, roles[4].Escape);
    }

    [Fact]
    public void FreeStaffIsPinnedWhenClear()
    {
        LayoutLabel[] labels = [Fit(0, x: 0), Short(1, x: 100)];
        bool[] pinned = Pin(labels, obstacles: EmptyObstacles(2));
        Assert.True(pinned[0]);
        Assert.True(pinned[1]);
    }

    [Fact]
    public void FitIsPinnedEvenWhenStaffHitsObstacle()
    {
        LayoutLabel longLabel = Fit(0, x: 0);
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[new LabelBox(-2, -2, 2, 2)]];
        Assert.True(Pin([longLabel], obstacles)[0]);
    }

    [Fact]
    public void ShortIsNotPinnedWhenStaffHitsObstacle()
    {
        LayoutLabel shortLabel = Short(0, x: 0);
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[new LabelBox(-2, -2, 2, 2)]];
        Assert.False(Pin([shortLabel], obstacles)[0]);
    }

    [Fact]
    public void OverlappingShortIsNotPinnedWhenFitStays()
    {
        LayoutLabel[] labels = [Fit(0, x: 0), Short(1, x: 0)];
        bool[] pinned = Pin(labels, EmptyObstacles(2));
        Assert.True(pinned[0]);
        Assert.False(pinned[1]);
    }

    private static bool[] Pin(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        LabelCandidate[] staff = [.. labels.Select(LabelCandidates.Default)];
        return LabelClassifier.PinClear(labels, staff,
            (i, candidate) => !obstacles[i].Any(box => LabelGeometry.IntersectsObstacle(candidate, box)));
    }

    private static IReadOnlyList<IReadOnlyList<LabelBox>> EmptyObstacles(int count) => [.. Enumerable.Repeat((IReadOnlyList<LabelBox>)[], count)];

    private static LayoutLabel Fit(int id, double x) => Label(id, id, 0, 10, x: x);

    private static LayoutLabel Short(int id, double x) => Label(id, id, 0, 1, x: x);

    private static LayoutLabel Label(int id, double length, double width = 3, double fitClearance = 0, int sequence = 0) =>
        Label(id, chainId: 0, sequence, length, width, fitClearance);

    private static LayoutLabel Label(int id, int chainId, int sequence, double length, double width = 3, double fitClearance = 0, double x = double.NaN)
    {
        var origin = new LabelPoint(double.IsNaN(x) ? sequence : x, 0);
        return new LayoutLabel(id, chainId, sequence, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), width, 1, 0, fitClearance);
    }
}
