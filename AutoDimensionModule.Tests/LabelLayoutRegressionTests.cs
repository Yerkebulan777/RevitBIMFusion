using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutRegressionTests
{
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
        var first = LabelCandidates.Enumerate(label, role, LabelSearchRange.All, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        var second = LabelCandidates.Enumerate(label, role, LabelSearchRange.All, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        for (int i = 0; i < first.Length; i++)
        {
            Assert.Same(first[i], second[i]);
        }
    }

    private static LayoutLabel Label(double x, double y) =>
        new(0, 0, 0, 0.01, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1, ChainKey: "chain", RowPitch: 10, InnerAlongStep: 20);
}
