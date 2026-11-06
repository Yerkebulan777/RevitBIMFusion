using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("Ledger score thresholds")]
public sealed class LedgerScoreThresholdTests
{
    [Fact]
    public void ZeroTieMarginStillSelectsTheUniqueBestOwner()
    {
        double saved = DimensionThresholds.DimLineScoreTieShare;
        try
        {
            DimensionThresholds.DimLineScoreTieShare = 0;
            ChainFact[] chains = [Chain(0, 0), Chain(1, 1)];
            Assert.All(ReferenceLedger.AssignWitnessOwners(chains)[0], owner => Assert.NotNull(owner));
            ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains, pieces => [.. pieces.Select(piece => new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 0, 0, []) { Score = chains[piece.Chain].Score })]);
            Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        }
        finally
        {
            DimensionThresholds.DimLineScoreTieShare = saved;
        }
    }

    private static ChainFact Chain(int id, double center) => new(id, false, 1, 0, id * 500,
        [new(0, -100, 100, 1, WitnessHost.Along), new(1000, -100, 100, 2, WitnessHost.Along)],
        [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000) { MeanDensity = center });
}
