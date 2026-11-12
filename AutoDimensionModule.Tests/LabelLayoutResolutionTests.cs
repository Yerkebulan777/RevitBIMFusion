using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutResolutionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ReuseRequiresMatchingInputsAndAcceptedMeasurements(int change)
    {
        LayoutLabel planned = Label("planned");
        LayoutLabel actualLabel = Label("actual");
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        LabelLayoutResult forecastResult = LabelBatchLayout.ArrangeLabels([planned], obstacles);
        ChainFact chain = Chain();
        var forecast = new LabelLayoutReuse.Forecast([planned], obstacles, [10], forecastResult, [chain]);
        ChainFact actualChain = change == 2 ? chain with { Witnesses = [chain.Witnesses[0] with { HostId = 999 }, chain.Witnesses[1]] } : chain;
        if (change == 1)
        {
            actualLabel = actualLabel with { Origin = new LabelPoint(10, 10) };
        }
        var actual = new LabelLayoutReuse.Actual([actualLabel], obstacles, 1, () => ([actualChain], 0), () => [10]);
        LabelLayoutResult fallback = LabelBatchLayout.ArrangeLabels([actualLabel], obstacles);
        int solves = 0;

        var resolved = LabelLayoutReuse.Resolve(forecast, actual, _ => { solves++; return fallback; });

        Assert.Equal(change == 0, resolved.Reused);
        Assert.Equal(change == 0 ? 0 : 1, solves);
        Assert.Equal(change != 1, resolved.InputsMatch);
        Assert.Equal(actual.Labels.Select(LabelCandidates.BuildTextKey), resolved.Layout.Plans.SelectMany(p => p.TextKeys));
    }

    [Fact]
    public void NoForecastSolvesWithoutReadingMeasurements()
    {
        LayoutLabel label = Label("actual");
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        var actual = new LabelLayoutReuse.Actual([label], obstacles, 1,
            () => throw new InvalidOperationException("Unexpected read"), () => throw new InvalidOperationException("Unexpected read"));
        LabelLayoutResult fallback = LabelBatchLayout.ArrangeLabels([label], obstacles);

        var resolved = LabelLayoutReuse.Resolve(null, actual, _ => fallback);

        Assert.False(resolved.Reused);
        Assert.Null(resolved.InputsMatch);
        Assert.Same(fallback, resolved.Layout);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ReusedLayoutKeepsApplyFailureAndUnreadResults(bool writeFails, bool unread)
    {
        LayoutLabel planned = Label("planned");
        LayoutLabel actualLabel = Label("actual");
        LabelCandidate plannedCandidate = LabelCandidates.CreateDefaultCandidate(planned) with { Position = new LabelPoint(0, 1), HasLeader = true };
        var component = new LabelComponentPlan([plannedCandidate.TextKey], [plannedCandidate]);
        var forecastResult = new LabelLayoutResult([plannedCandidate], 0, [component]);
        IReadOnlyList<LabelQuad>[] obstacles = [[]];
        ChainFact chain = Chain();
        var forecast = new LabelLayoutReuse.Forecast([planned], obstacles, [10], forecastResult, [chain]);
        var actual = new LabelLayoutReuse.Actual([actualLabel], obstacles, 1, () => ([chain], 0), () => [10]);
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(actualLabel);
        var resolved = LabelLayoutReuse.Resolve(forecast, actual, _ => throw new InvalidOperationException("Unexpected solve"));

        LabelViewApplyResult applied = LabelApply.ApplyPlannedPositions(resolved.Layout.Plans, _ => snapshot, (_, _) => !writeFails);
        var quality = LabelApply.MeasureAppliedLayout([snapshot], resolved.Layout, applied,
            _ => unread ? null : resolved.Layout.Placements[0]!.Position, (_, _) => 0);

        Assert.True(resolved.Reused);
        Assert.Equal(writeFails, applied.AbortTransaction);
        Assert.Equal(unread ? 1 : 0, quality.Unread);
    }
    private static ChainFact Chain() => new(10, false, 1, 0, 0,
        [new WitnessFact(0, -100, 100, 10, WitnessHost.Grid) { ReferenceKey = "grid" },
         new WitnessFact(1000, -100, 100, 11, WitnessHost.Crossing) { ReferenceKey = "wall" }],
        [], 3000, "", 0, TraceId: 10);

    private static LayoutLabel Label(string key)
    {
        var point = new LabelPoint(0, 0);
        return new LayoutLabel(0, 0, 0, 2, point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.4, 0.15, ChainKey: key, CharCount: 3);
    }
}


