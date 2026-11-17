using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

// The decision wiring that PlanDimensionCoordinator used to hold inline: expected set, fallback baseline, rollback vs keep.
public sealed class PlanJudgeTests
{
    private static readonly PlanVerification.CompletionState _complete = new(
        LabelApply.SummarizeResults([], abortTransaction: false), true, true, 0, 0);

    private static ChainFact Chain(params long[] hosts) => new(1, false, 1, 0, 0, [.. hosts.Select((host, i) => new WitnessFact(i * 1000, 0, 0, host, WitnessHost.Crossing))], [], 3000, "", 0, TraceId: 1);

    private static PlanVerification.Observed Observed(ChainFact[] chains, int unread = 0, int solvedU = 0, int factC = 0, int appliedU = 0, int appliedC = 0)
        => new(chains, unread, solvedU, factC, new PlanVerification.Applied(appliedU, appliedC, 0));

    private static PlanVerification.Forecast Forecast(params ChainFact[] r0) => new(new PlanKey(0, 0, 2, 0), 2, r0, ConflictReport.Empty);

    [Fact]
    public void ForecastR0IsTheExpectedSetNotWhatPlacementAskedFor()
    {
        PlanVerification.Verdict verdict = PlanVerification.Judge(Forecast(Chain(1, 2, 3)), null, [], Observed([Chain(1, 2)]), _complete);

        Assert.StartsWith("Потеряно нужное измерение", verdict.RollbackMessage);
        Assert.Null(verdict.Result);
        Assert.False(verdict.QualityComplete);
        Assert.Equal(2, verdict.Required);
    }

    [Fact]
    public void WithoutForecastTheExpectedSetIsWhatPlacementAskedFor()
    {
        PlanVerification.Verdict kept = PlanVerification.Judge(null, null, [Chain(1, 2)], Observed([Chain(1, 2)]), _complete);
        Assert.Null(kept.RollbackMessage);
        Assert.True(kept.QualityComplete);
        Assert.Equal(1, kept.Required);

        PlanVerification.Verdict lost = PlanVerification.Judge(null, null, [Chain(1, 2, 3)], Observed([Chain(1, 2)]), _complete);
        Assert.StartsWith("Потеряно нужное измерение", lost.RollbackMessage);
    }

    [Fact]
    public void UnconfirmedMeasurementRollsBackWithItsOwnMessage()
    {
        PlanVerification.Verdict verdict = PlanVerification.Judge(null, null, [Chain(1, 2)], Observed([Chain(1, 2)], unread: 1), _complete);

        Assert.StartsWith("Не удалось подтвердить измерение", verdict.RollbackMessage);
        Assert.Null(verdict.Result);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, true)]
    [InlineData(0, 0, 1, 0, false)]
    [InlineData(0, 0, 0, 1, false)]
    public void WithoutForecastTheBaselineIsThePreApplyLayout(int solvedU, int factC, int appliedU, int appliedC, bool complete)
    {
        PlanVerification.Verdict verdict = PlanVerification.Judge(null, null, [Chain(1, 2)], Observed([Chain(1, 2)], solvedU: solvedU, factC: factC, appliedU: appliedU, appliedC: appliedC), _complete);

        Assert.Null(verdict.RollbackMessage);
        Assert.Equal(complete, verdict.QualityComplete);
        Assert.Equal(complete, verdict.Result!.IsComplete);
    }

    private static ChainFact Horizontal(int trace, double perpMm, params WitnessFact[] witnesses)
        => new(trace, false, 1, 0, perpMm, witnesses, [], 3000, "", 0, TraceId: trace);

    private static WitnessFact Witness(double alongMm, long host) => new(alongMm, -3000, -1000, host, WitnessHost.Crossing);

    // outer carries the witnesses of both; inner (host 4, 5) crosses the outer chain's witness lines.
    private static ChainFact Outer() => Horizontal(1, 0, Witness(0, 1), Witness(2000, 2), Witness(4000, 3));

    private static ChainFact Inner() => Horizontal(2, -500, Witness(1000, 4), Witness(3000, 5));

    [Fact]
    public void WithoutForecastCrossingsMayNotGrowPastWhatPlacementAskedFor()
    {
        PlanVerification.Verdict grown = PlanVerification.Judge(null, null, [Outer()], Observed([Outer(), Inner()]), _complete);
        Assert.Null(grown.RollbackMessage);
        Assert.True(grown.Measurements.X > 0);
        Assert.False(grown.QualityComplete);

        PlanVerification.Verdict same = PlanVerification.Judge(null, null, [Outer(), Inner()], Observed([Outer(), Inner()]), _complete);
        Assert.True(same.Measurements.X > 0);
        Assert.True(same.QualityComplete);
    }

    [Fact]
    public void QualityProblemsKeepTheDimensionsInsteadOfRollingBack()
    {
        PlanVerification.Verdict verdict = PlanVerification.Judge(null, null, [Chain(1, 2)], Observed([Chain(1, 2)], appliedU: 3), _complete);

        Assert.Null(verdict.RollbackMessage);
        Assert.False(verdict.Result!.IsComplete);
        Assert.Contains("замечания к качеству", verdict.Result.Message);
    }

    [Fact]
    public void ForecastBaselineIsUsedWhenThereIsOne()
    {
        // Pre-Apply layout would allow U 2, but the forecast promised 0.
        var forecast = new PlanVerification.Forecast(new PlanKey(0, 0, 1, 0), 0, [Chain(1, 2)], ConflictReport.Empty);
        PlanVerification.Verdict verdict = PlanVerification.Judge(forecast, null, [], Observed([Chain(1, 2)], solvedU: 2, appliedU: 2), _complete);

        Assert.Null(verdict.RollbackMessage);
        Assert.False(verdict.QualityComplete);
    }

    [Fact]
    public void CreationLogMarksMismatchAndWarnsAboutLostR0()
    {
        PlanVerification.Forecast forecast = Forecast(Chain(1, 2, 3));
        var clean = PlanVerification.CompareCreation(forecast, forecast.R0Chains, new LabelLayoutResult([null, null], 0), ConflictReport.Empty);
        var cleanLog = PlanVerification.DescribeCreation(forecast, clean, 0, 0, 2);
        Assert.Equal([(false, "Placement check: forecast U 0, C 0, labels 2, R0 2; actual U 0, C 0, labels 2, R0 2.")], cleanLog);

        var lost = PlanVerification.CompareCreation(forecast, [Chain(1, 3)], new LabelLayoutResult([null, null], 0), ConflictReport.Empty);
        var lostLog = PlanVerification.DescribeCreation(forecast, lost, 0, 0, 2);
        Assert.EndsWith(" - mismatch (plan-regress).", lostLog[0].Text);
        Assert.False(lostLog[0].Warning);
        Assert.True(lostLog[1].Warning);
        Assert.StartsWith("Placement: R0 lost after NewDimension", lostLog[1].Text);
    }
}
