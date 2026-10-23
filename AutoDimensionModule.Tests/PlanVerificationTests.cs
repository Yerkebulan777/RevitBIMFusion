using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanVerificationTests
{
    private static ChainFact Chain(params long[] hosts) => new(1, false, 1, 0, 0, [.. hosts.Select((host, i) => new WitnessFact(i * 1000, 0, 0, host, WitnessHost.Crossing))], [], 3000, "", 0, TraceId: 1);

    [Fact]
    public void NewDimensionReportsMissingR0AndChangedLabelCount()
    {
        var forecast = new PlanVerification.Forecast(new PlanKey(0, 0, 2, 0), 2, [Chain(1, 2, 3)], ConflictReport.Empty);
        var unchangedLayout = new LabelLayoutResult([null, null], 0);
        PlanVerification.Creation unchanged = PlanVerification.CompareCreation(forecast, forecast.R0Chains, unchangedLayout, ConflictReport.Empty);
        Assert.False(unchanged.Regressed);
        Assert.Empty(unchanged.Lost);
        Assert.Equal(2, unchanged.Coverage);

        PlanVerification.Creation countOnly = PlanVerification.CompareCreation(forecast, forecast.R0Chains, new LabelLayoutResult([null], 0), ConflictReport.Empty);
        Assert.True(countOnly.Regressed);
        Assert.Empty(countOnly.Lost);
        Assert.Equal(2, countOnly.Coverage);

        PlanVerification.Creation actual = PlanVerification.CompareCreation(forecast, [Chain(1, 3)], unchangedLayout, ConflictReport.Empty);
        Assert.True(actual.Regressed);
        Assert.Equal(2, actual.Lost.Length);
        Assert.Equal(0, actual.Coverage);
        Assert.Equal(2, actual.LostDetails.Length);
    }

    [Fact]
    public void NewDimensionAndApplyKeepDistinctRegressionRules()
    {
        var forecast = new PlanVerification.Forecast(new PlanKey(1, 1, 0, 0), 0, [], ConflictReport.Empty);
        Assert.True(PlanVerification.CompareCreation(forecast, [], new LabelLayoutResult([], 0), ConflictReport.Empty).Regressed);
        Assert.False(PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(0, 0, 2, true)).Regressed);
        var applied = PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(2, 1, 3, true));
        Assert.True(applied.Regressed);
        Assert.True(applied.Cancelled);
        Assert.Equal(3, applied.Unread);
    }

    [Fact]
    public void ConflictOnlyMismatchKeepsCreationVerdictButRegressesAfterApply()
    {
        var forecast = new PlanVerification.Forecast(default, 0, [], ConflictReport.Empty);
        ConflictReport conflicts = ConflictReport.Empty with { Pairs = ["#1@0×obstacle"] };
        PlanVerification.Creation created = PlanVerification.CompareCreation(forecast, [], new LabelLayoutResult([], 0), conflicts);
        Assert.False(created.Regressed);
        Assert.Single(created.OnlyFact);
        Assert.True(PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(0, 1, 0, false)).Regressed);
    }

    [Fact]
    public void CreationConsolidatesInputAndPlacementDifferences()
    {
        var label = new LayoutLabel(0, 0, 0, 1, default, default, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1);
        ConflictReport Report(LayoutLabel input, bool placed) => LabelGeometry.BuildConflictReport([input], [LabelCandidates.CreateDefaultCandidate(input)], [LabelCandidates.CreateDefaultCandidate(input)], (_, _) => 0, _ => 1, _ => placed, _ => [], [new LabelTrace { Rank = 0 }]);
        ConflictReport before = Report(label, true);
        ConflictReport after = Report(label with { StaysInRoom = null }, false);
        var forecast = new PlanVerification.Forecast(default, 1, [], before);
        var comparison = PlanVerification.CompareCreation(forecast, [], new LabelLayoutResult([null], 1), after);
        Assert.Equal(1, comparison.InputDifferences.Count);
        Assert.Equal(1, comparison.PlacementDifferences.Count);
        Assert.Single(comparison.OnlyPlanned);
    }
}
