using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LedgerPriorityTests
{
    [Fact]
    public void LineTotalOutweighsDensityWeightAndCornerProtection()
    {
        ChainFact donor = Chain(0, -500, 0, 0, 1000, 2000) with { Weight = BoundaryWeight.Insulation, RoomCount = 0 };
        donor = donor with { Witnesses = [donor.Witnesses[0], donor.Witnesses[1] with { IsCorner = true }, donor.Witnesses[2]] };
        ChainFact owner = Chain(1, 500, 1, -500, 1000, 2500);
        LedgerOwner?[][] result = ReferenceLedger.AssignWitnessOwners([donor, owner]);
        Assert.Equal(new LedgerOwner(1, 1), result[0][1]);
        Assert.Null(result[1][1]);
    }

    [Fact]
    public void DensityIsAlreadyPartOfLineTotal()
    {
        ChainFact dense = Chain(0, -500, 1, 0, 1000, 2000) with { Score = new DimLineScore(1, 1, 1000, CrowdedCount: 1) { OwnWall = 1 } };
        ChainFact sparse = Chain(1, 500, 0, -500, 1000, 2500) with { Score = new DimLineScore(0, 0, 1000) };
        Assert.True(dense.Score!.Value.Density < sparse.Score!.Value.Density);
        Assert.True(dense.Score.Value.Total > sparse.Score.Value.Total);
        Assert.Equal(new LedgerOwner(0, 1), ReferenceLedger.AssignWitnessOwners([dense, sparse])[1][1]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CornerAndOwnLineCrossingEachAddHalfPoint(bool corner, bool crossing)
    {
        ChainFact first = Chain(0, -500, 0, 0, 1000, 2000);
        ChainFact second = Chain(1, 500, 0, -500, 1000, 2500);
        first = first with { Witnesses = [first.Witnesses[0], first.Witnesses[1] with { IsCorner = corner, CrossesLine = crossing }, first.Witnesses[2]] };
        Assert.Equal(new LedgerOwner(0, 1), ReferenceLedger.AssignWitnessOwners([first, second])[1][1]);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void MeasuredWallBonusRequiresTwoCrossingFacesOfSameHost(bool measured, bool wins)
    {
        ChainFact first = Chain(0, -500, 0, 0, 1000, 1100, 2000);
        first = first with { Witnesses = [first.Witnesses[0], first.Witnesses[1] with { Host = WitnessHost.Crossing }, first.Witnesses[2] with { Host = measured ? WitnessHost.Crossing : WitnessHost.Along, HostId = 2 }, first.Witnesses[3]] };
        ChainFact second = Chain(1, 500, 0, -500, 1000, 2500);
        Assert.Equal(wins, ReferenceLedger.AssignWitnessOwners([first, second])[1][1] is not null);
    }

    [Fact]
    public void BestPerimeterWinsInsteadOfNearestPerimeter()
    {
        ChainFact room = Chain(0, 0, 0, 0, 1000, 2000);
        ChainFact near = Chain(1, 500, 0, -500, 1000, 2500) with { IsPerimeter = true };
        ChainFact far = Chain(2, 2500, 1, -1000, 1000, 3000) with { IsPerimeter = true };
        LedgerOwner?[][] result = ReferenceLedger.AssignWitnessOwners([room, near, far]);
        Assert.Equal(new LedgerOwner(2, 1), result[0][1]);
        Assert.Equal(new LedgerOwner(2, 1), result[1][1]);
    }

    [Theory]
    [InlineData(0.04, true)]
    [InlineData(0.06, false)]
    public void ScoreTieUsesShiftNormalThenKeepsBoth(double difference, bool normalWins)
    {
        ChainFact first = Chain(0, -500, 0, 0, 1000, 2000) with { ShiftNormal = new LabelPoint(0, 1) };
        ChainFact second = Chain(1, 500, difference, -500, 1000, 2500) with { ShiftNormal = new LabelPoint(0, -1) };
        LedgerOwner?[][] result = ReferenceLedger.AssignWitnessOwners([first, second]);
        Assert.Equal(normalWins, result[1][1] is not null);
        Assert.Equal(!normalWins, result[0][1] is not null);
        second = second with { Score = first.Score, ShiftNormal = first.ShiftNormal };
        Assert.All(ReferenceLedger.AssignWitnessOwners([first, second]).SelectMany(row => row), Assert.Null);
    }

    [Fact]
    public void FullyCoveredEqualScoreAndNormalRetainsBothChains()
    {
        ChainFact first = Chain(0, -500, 0, 1000, 2000);
        ChainFact second = Chain(1, 500, 0, 0, 1000, 2000, 3000);
        Assert.All(ReferenceLedger.AssignWitnessOwners([first, second]).SelectMany(row => row), Assert.Null);
    }

    [Fact]
    public void UnknownScoreRetainsTheDuplicateForDiagnosis()
    {
        ChainFact first = Chain(0, -500, 0, 0, 1000, 2000) with { Score = null };
        ChainFact second = Chain(1, 500, 1, -500, 1000, 2500);
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners([first, second]);
        Assert.Null(owners[0][1]);
        Assert.Null(owners[1][1]);
        Assert.NotNull(DimensionAnalysis.FindDuplicateWitnesses(first, second));
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(0, 2, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 0)]
    public void EpsilonTieGroupIsAnchoredAtGlobalBest(int a, int b, int c)
    {
        ChainFact[] chains =
        [Chain(0, -500, 0, 0, 1000, 2000), Chain(1, 0, 0.04, 0, 1000, 2000), Chain(2, 500, 0.08, 0, 1000, 2000)];
        chains[1] = chains[1] with { ShiftNormal = new LabelPoint(0, -1) };
        chains[2] = chains[2] with { ShiftNormal = new LabelPoint(0, -1) };
        ChainFact[] permuted = [chains[a], chains[b], chains[c]];
        LedgerOwner?[][] owners = ReferenceLedger.AssignWitnessOwners(permuted);
        for (int i = 0; i < permuted.Length; i++)
        {
            Assert.All(owners[i], owner => Assert.Equal(permuted[i].DimensionId != 0, owner is null));
        }
    }

    private static ChainFact Chain(int id, double perp, double center, params double[] positions) =>
        new(id, false, 1, 0, perp, [.. positions.Select((x, i) => new WitnessFact(x, -100, 100, i + 1, WitnessHost.Along))],
            [new LabelFact(200, 100, false)], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000) { MeanDensity = center })
        { ShiftNormal = new LabelPoint(0, 1) };
}
