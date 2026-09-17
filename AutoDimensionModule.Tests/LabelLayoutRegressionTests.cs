using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutRegressionTests
{
    [Theory]
    [InlineData(0.05, 0.1, true)]
    [InlineData(0.1, 0.1, false)]
    [InlineData(0.2, 0.1, false)]
    [InlineData(-10, 0.1, true)]
    public void DisjointRangesUseChainOrderTolerance(double along, double tolerance, bool blocked)
    {
        LayoutLabel first = Label(0, 0) with { Length = 10, OrderTolerance = tolerance };
        LayoutLabel second = Label(along, 40) with { Id = 1, Sequence = 1, Length = 10 };
        LabelCandidate[] defaults = [LabelCandidates.Default(first), LabelCandidates.Default(second)];
        Assert.False(LabelGeometry.Conflicts(defaults[0], defaults[1]));
        Assert.Equal(blocked, LabelGeometry.Blocks(defaults[0], defaults[1]));
    }

    [Fact]
    public void ZeroViewBudgetDoesNotReportObstacleExhaustion()
    {
        var result = LabelBatchLayout.Run([Label(0, 0)], [[]], TimeSpan.Zero);
        Assert.Null(result.Placements[0]);
        Assert.Equal(LabelSolveStatus.TimeLimit, Assert.Single(result.Plans).SearchStatus);
    }

    [Fact]
    public void RankedEnumerationMaterializesOnlyRequestedPrefixAndReusesCache()
    {
        LayoutLabel label = Label(0, 0);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var cache = new Dictionary<string, LabelCandidate>();
        var first = LabelCandidates.Enumerate(label, role, false, LabelSearchRange.All, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        var second = LabelCandidates.Enumerate(label, role, false, LabelSearchRange.All, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        for (int i = 0; i < first.Length; i++)
        {
            Assert.Same(first[i], second[i]);
        }
    }

    private static LayoutLabel Label(double x, double y) =>
        new(0, 0, 0, 0.01, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1, ChainKey: "chain", RowPitch: 10, InnerAlongStep: 20);
}
