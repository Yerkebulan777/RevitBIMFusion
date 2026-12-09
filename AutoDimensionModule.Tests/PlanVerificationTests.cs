using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanVerificationTests
{
    private static ChainFact Chain(params long[] hosts) => new(1, false, 1, 0, 0, [.. hosts.Select((host, i) => new WitnessFact(i * 1000, 0, 0, host, WitnessHost.Crossing))], 3000, TraceId: 1);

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

        PlanVerification.Creation actual = PlanVerification.CompareCreation(forecast, [forecast.R0Chains[0] with { Witnesses = [forecast.R0Chains[0].Witnesses[0], forecast.R0Chains[0].Witnesses[2]] }], unchangedLayout, ConflictReport.Empty);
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
        Assert.False(PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(0, 0, 2)).Regressed);
        var applied = PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(2, 1, 3));
        Assert.True(applied.Regressed);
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
        Assert.True(PlanVerification.CompareApply(forecast.Key, new PlanVerification.Applied(0, 1, 0)).Regressed);
    }

    [Fact]
    public void CreationConsolidatesInputAndPlacementDifferences()
    {
        var label = new LayoutLabel(0, 0, 0, 1, default, default, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1);
        ConflictReport Report(LayoutLabel input, bool placed, IReadOnlyList<LabelObstacle>? obstacles = null) => LabelGeometry.BuildConflictReport([input], [LabelCandidates.CreateDefaultCandidate(input)], [LabelCandidates.CreateDefaultCandidate(input)], (_, _) => 0, _ => 1, _ => placed, _ => obstacles ?? [], [new LabelTrace { Rank = 0 }]);
        ConflictReport before = Report(label, true);
        ConflictReport after = Report(label, false, [new LabelObstacle(default, "wall")]);
        var forecast = new PlanVerification.Forecast(default, 1, [], before);
        var comparison = PlanVerification.CompareCreation(forecast, [], new LabelLayoutResult([null], 1), after);
        Assert.Equal(1, comparison.InputDifferences.Count);
        Assert.Equal(1, comparison.PlacementDifferences.Count);
        Assert.Single(comparison.OnlyPlanned);
    }

    [Fact]
    public void ChangedPlacementIsMismatchEvenWhenCountsAndConflictSetsMatch()
    {
        var label = new LayoutLabel(0, 0, 0, 1, default, default, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1);
        LabelCandidate planned = LabelCandidates.CreateDefaultCandidate(label);
        var before = new ConflictReport([], new Dictionary<string, string>(), ["#1@0"], [planned], [true], [[]], [label], [null]);
        var after = before with { Final = [planned with { Position = new LabelPoint(100 / 304.8, 0) }] };
        var forecast = new PlanVerification.Forecast(new PlanKey(0, 0, 0, 0), 1, [], before);

        PlanVerification.Creation comparison = PlanVerification.CompareCreation(forecast, [], new LabelLayoutResult([planned], 0), after);

        Assert.Empty(comparison.OnlyFact);
        Assert.Empty(comparison.OnlyForecast);
        Assert.Empty(comparison.Lost);
        Assert.Equal(1, comparison.PlacementDifferences.Count);
        Assert.True(comparison.Regressed);
    }

    [Fact]
    public void ConfirmedGeometricRepresentativePreservesRequiredMeasurement()
    {
        ChainFact baseline = Chain(1, 2);
        ChainFact representative = baseline with
        {
            DimensionId = 2,
            PerpMm = 500,
            Witnesses = [baseline.Witnesses[0], new WitnessFact(990, 0, 0, 2, WitnessHost.Crossing)],
        };
        var forecast = new PlanVerification.Forecast(new PlanKey(0, 0, 1, 0), 1, [baseline], ConflictReport.Empty);

        PlanVerification.Creation comparison = PlanVerification.CompareCreation(forecast, [representative], new LabelLayoutResult([null], 0), ConflictReport.Empty);

        Assert.Empty(comparison.Lost);
        Assert.Equal(1, comparison.Coverage);
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(2, 1, -1)]
    [InlineData(3, 3, -1)]
    public void DuplicateCoefficientDependsOnlyOnPresence(int copies, int segments, int coefficient)
    {
        ChainFact[] chains = [.. Enumerable.Range(0, copies).Select(i => Chain(1, 2) with { DimensionId = i + 1, PerpMm = i * 100 })];

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements(chains, chains, 0);

        Assert.Equal(segments, measured.DuplicateSegments);
        Assert.Equal(segments * 2, measured.DuplicateFaces);
        Assert.Equal(coefficient, measured.D);
        Assert.False(measured.MustRollback);
    }

    [Theory]
    [InlineData(49.9, 3000, false)]
    [InlineData(50, 3000, false)]
    [InlineData(50.1, 3000, true)]
    [InlineData(10, 3000.1, true)]
    public void RepresentativeRequiresAdjacentMatchingEndsWithinNeighbourLimits(double shift, double distance, bool lost)
    {
        ChainFact baseline = Chain(1, 2) with { RoomIds = [100] };
        ChainFact replacement = baseline with
        {
            PerpMm = distance,
            Witnesses = [baseline.Witnesses[0], new WitnessFact(1000 - shift, 0, 0, 2, WitnessHost.Crossing)],
        };

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([baseline], [replacement], 0);

        Assert.Equal(lost, measured.MustRollback);
        Assert.Single(measured.ExactLost);
        Assert.Equal(lost ? 1 : 0, measured.Lost.Length);
    }

    [Fact]
    public void EndpointsOnDifferentSegmentsDoNotPreserveRequiredMeasurement()
    {
        ChainFact baseline = Chain(1, 2);
        ChainFact split = baseline with { Witnesses = [baseline.Witnesses[0], new WitnessFact(500, 0, 0, 3, WitnessHost.Crossing), baseline.Witnesses[1]] };

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([baseline], [split], 0);

        Assert.Single(measured.Lost);
        Assert.True(measured.MustRollback);
    }

    [Fact]
    public void UnconfirmedMeasurementRequiresRollbackEvenWhenKnownSegmentsArePresent()
    {
        ChainFact baseline = Chain(1, 2);

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([baseline], [baseline], 1);

        Assert.Empty(measured.Lost);
        Assert.True(measured.MustRollback);
    }

    [Fact]
    public void SharedEndOfDifferentMeasurementsIsNotADuplicateSegment()
    {
        ChainFact left = Chain(1, 2);
        ChainFact right = left with
        {
            DimensionId = 2,
            Witnesses = [left.Witnesses[1], new WitnessFact(2000, 0, 0, 3, WitnessHost.Crossing)],
        };

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([left, right], [left, right], 0);

        Assert.Equal(1, measured.D);
        Assert.Equal(0, measured.DuplicateSegments);
        Assert.False(measured.MustRollback);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void OnlyOriginalChainMayKeepItsExactMeasurementOutsideNeighbourRange(int actualTrace, bool lost)
    {
        ChainFact baseline = Chain(1, 2) with { TraceId = 1 };
        ChainFact actual = baseline with { TraceId = actualTrace, PerpMm = 3000.1 };

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([baseline], [actual], 0);

        Assert.Equal(lost, measured.MustRollback);
        Assert.Empty(measured.ExactLost);
    }

    [Fact]
    public void ExactAdjacentSegmentWithGridNextToStrongerWallOnMergedChainIsPreserved()
    {
        var source = new ChainFact(
            1,
            false,
            1,
            0,
            0,
            [
                new WitnessFact(5375, 0, 0, 6283177, WitnessHost.Crossing) { Weight = BoundaryWeight.Brickwork },
                new WitnessFact(7200, 0, 0, 5113563, WitnessHost.Grid) { Weight = BoundaryWeight.Auxiliary },
            ],
            3000,
            TraceId: 396);
        var merged = new ChainFact(
            2,
            false,
            1,
            0,
            0,
            [
                new WitnessFact(5375, 0, 0, 6283177, WitnessHost.Crossing) { Weight = BoundaryWeight.Brickwork },
                new WitnessFact(7200, 0, 0, 5113563, WitnessHost.Grid) { Weight = BoundaryWeight.Auxiliary },
                new WitnessFact(7230, 0, 0, 6282886, WitnessHost.Crossing) { Weight = BoundaryWeight.Brickwork },
            ],
            3000,
            TraceId: 424);

        PlanVerification.Measurements measured = PlanVerification.VerifyMeasurements([source], [merged], 0);

        Assert.False(measured.MustRollback);
        Assert.Empty(measured.Lost);
        Assert.Empty(measured.ExactLost);
    }

    [Fact]
    public void MergedDescendantMayKeepExactMeasurementOutsideNeighbourRange()
    {
        var ids = new TraceIds();
        int p1 = ids.Allocate();
        int p2 = ids.Allocate();
        int mergedId = ids.Allocate(p1, p2);
        int otherId = ids.Allocate();
        ChainFact baseline = Chain(1, 2) with { TraceId = p1 };
        ChainFact movedDescendant = baseline with { TraceId = mergedId, PerpMm = 3000.1 };
        ChainFact movedOther = baseline with { TraceId = otherId, PerpMm = 3000.1 };

        PlanVerification.Measurements kept = PlanVerification.VerifyMeasurements([baseline], [movedDescendant], 0, ids);
        PlanVerification.Measurements lost = PlanVerification.VerifyMeasurements([baseline], [movedOther], 0, ids);

        Assert.False(kept.MustRollback);
        Assert.Empty(kept.Lost);
        Assert.True(lost.MustRollback);
        Assert.Single(lost.Lost);
    }
}
