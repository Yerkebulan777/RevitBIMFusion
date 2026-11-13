using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LedgerOutcomeTests
{
    [Fact]
    public void AuditRetainsAllPiecesOfSplitChain()
    {
        ChainFact[] original = [Chain(0, 0, 1000, 2000)];
        var plan = new ReferenceLedger.SegmentPlan([new(0, [0, 1]), new(0, [1, 2])], [], 0);

        var outcome = plan.Audit(original);

        Assert.Equal(2, outcome.Retained.Length);
        Assert.Equal(new[] { 0d, 1000d }, outcome.Retained[0].Witnesses.Select(w => w.AlongMm));
        Assert.Equal(new[] { 1000d, 2000d }, outcome.Retained[1].Witnesses.Select(w => w.AlongMm));
        Assert.False(outcome.Measurements.MustRollback);
    }

    [Fact]
    public void AuditReportsMissingMeasurement()
    {
        ChainFact[] original = [Chain(0, 0, 1000, 2000)];
        var plan = new ReferenceLedger.SegmentPlan([new(0, [0, 1])], [], 0);

        var outcome = plan.Audit(original);

        Assert.True(outcome.Measurements.MustRollback);
        Assert.Single(outcome.Measurements.Lost);
    }

    private static ChainFact Chain(int id, params double[] positions) =>
        new(id, false, 1, 0, 0,
            [.. positions.Select(x => new WitnessFact(x, -100, 100, (long)x + 1, WitnessHost.Along) { Weight = BoundaryWeight.Brickwork })],
            [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000))
        { ShiftNormal = new LabelPoint(0, 1) };
}
