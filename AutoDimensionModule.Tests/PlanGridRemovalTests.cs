using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanGridRemovalTests
{
    [Fact]
    public void RejectedLowerPriorityRemovalDoesNotRemoveTheHigherPriorityEndInstead()
    {
        WitnessFact auxiliary = Face(0, 1) with { Weight = BoundaryWeight.Auxiliary };
        WitnessFact invisible = Face(100, 2) with { Weight = BoundaryWeight.Invisible };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, auxiliary, invisible, Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = PlanGridRemoval.Run([chain], TextLayoutPreparation<string>.Forecast,
            (_, kept, current) => kept.Contains(1) ? Retain(chain, kept) : null);

        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
    }

    [Theory]
    [InlineData(false, (int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.Auxiliary)]
    [InlineData(true, (int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.Auxiliary)]
    [InlineData(false, (int)BoundaryWeight.Invisible, 0)]
    [InlineData(false, 0, -1)]
    public void EqualPriorityEndsOfMovedSegmentAreBothPreserved(bool grid, int leftWeight, int rightWeight)
    {
        WitnessFact left = Face(0, 1) with { Weight = (BoundaryWeight)leftWeight };
        WitnessFact right = Face(100, 2, grid) with { Weight = (BoundaryWeight)rightWeight };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, left, right, Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.True(result.PerpendicularMm > 0);
    }

    [Theory]
    [InlineData(false, (int)BoundaryWeight.Invisible)]
    [InlineData(true, (int)BoundaryWeight.Invisible)]
    [InlineData(false, 0)]
    [InlineData(true, -1)]
    public void InvisibleAndUnknownSupportsAreRemovedBeforeAuxiliaryAndGrid(bool grid, int rawWeight)
    {
        WitnessFact auxiliary = Face(0, 1, grid) with { Weight = BoundaryWeight.Auxiliary };
        WitnessFact invisible = Face(100, 2) with { Weight = (BoundaryWeight)rawWeight };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, auxiliary, invisible, Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal([1L, 3L], result.Chains[0].Fact.Witnesses.Select(w => w.HostId));
        Assert.Equal(0, result.PerpendicularMm);
        Assert.Equal([0, 2], result.References[0]);
    }

    [Fact]
    public void CrossingWallAtChainEndCanBeRemovedToImproveText()
    {
        WitnessFact support = Face(0, 1) with { Weight = BoundaryWeight.Invisible, CrossesLine = true };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, support, Face(100, 2), Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = Run(chain);
        Assert.DoesNotContain(result.Chains[0].Fact.Witnesses, witness => witness.HostId == 1);
    }

    [Fact]
    public void VisibleAuxiliaryCrossingWallAtChainEndIsNotRemovedToImproveText()
    {
        WitnessFact support = Face(0, 1) with { Weight = BoundaryWeight.Auxiliary, CrossesLine = true };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, support, Face(100, 2), Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = Run(chain);
        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
    }
    [Fact]
    public void CrossingWallFaceIsNotRemovedToImproveText()
    {
        WitnessFact support = Face(730, 3) with { Weight = BoundaryWeight.Auxiliary, CrossesLine = true };
        PlanEvaluation.Chain chain = Prepare(1, Face(0, 1), Face(700, 2), support, Face(1430, 4));
        PlanGridRemoval.Result result = Run(chain);
        Assert.Contains(result.Chains[0].Fact.Witnesses, witness => witness.HostId == 3);
    }

    [Fact]
    public void InnerFaceOfCoplanarEdgeWallWithoutCrossesLineIsNotRemovedToImproveText()
    {
        WitnessFact outer = Face(0, 1) with { Weight = BoundaryWeight.Insulation };
        WitnessFact inner = Face(250, 2) with { Weight = BoundaryWeight.Auxiliary, ThicknessMm = 250, CrossesLine = false };
        WitnessFact far = Face(2000, 3) with { Weight = BoundaryWeight.Brickwork };
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, outer, inner, far), new XyBox(-5, -0.01, 2, 0.01));

        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
    }

    [Theory]
    [InlineData((int)BoundaryWeight.Auxiliary, true)]
    [InlineData(0, true)]
    [InlineData(999, true)]
    [InlineData((int)BoundaryWeight.Insulation, false)]
    [InlineData((int)BoundaryWeight.RoomHole, false)]
    [InlineData((int)BoundaryWeight.Brickwork, false)]
    [InlineData((int)BoundaryWeight.Invisible, true)]
    public void OnlyAuxiliarySupportIsRemovedWhenPerpendicularMovementImproves(int rawWeight, bool auxiliaryOnly)
    {
        BoundaryWeight weight = (BoundaryWeight)rawWeight;
        WitnessFact support = Face(730, 3) with { Weight = weight };
        PlanEvaluation.Chain chain = Prepare(1, Face(0, 1), Face(700, 2), support, Face(1430, 4));
        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal(auxiliaryOnly ? 3 : 4, result.Chains[0].Fact.Witnesses.Count);
        Assert.Equal(!auxiliaryOnly, result.Chains[0].Fact.Witnesses.Any(w => w.HostId == 3));
        if (auxiliaryOnly)
        {
            Assert.Equal(0, result.PerpendicularMm);
            Assert.Contains(new PlanMeasure(true, 2, 700, 4, 1430), PlanCoverage.CollectMeasuredPairs(result.Required));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuxiliarySupportStaysWithoutPerpendicularMovementOrTwoOtherSupports(bool tooFewSupports)
    {
        WitnessFact support = Face(0, 1) with { Weight = BoundaryWeight.Auxiliary };
        PlanEvaluation.Chain chain = tooFewSupports
            ? WithObstacle(Prepare(1, support, Face(100, 2)), new XyBox(-5, -0.01, 5, 0.01))
            : Prepare(1, support, Face(2000, 2), Face(4000, 3));
        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
    }

    [Fact]
    public void InternalGridIsRemovedWhenWholeViewPerpendicularMovementImproves()
    {
        PlanEvaluation.Chain chain = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        PlanGridRemoval.Result result = PlanGridRemoval.Run([chain], TextLayoutPreparation<string>.Forecast, (i, kept, current) => Retain(chain, kept));

        Assert.Equal([1L, 2L, 4L], result.Chains[0].Fact.Witnesses.Select(w => w.HostId));
        Assert.Contains(new PlanMeasure(true, 2, 700, 4, 1430), PlanCoverage.CollectMeasuredPairs(result.Required));
        Assert.DoesNotContain(result.Required[0].Witnesses, w => w.Host == WitnessHost.Grid);
        Assert.Equal(0, result.Key.U);
        Assert.Equal(0, result.Key.C);
        Assert.Equal(0, result.PerpendicularMm);
        Assert.Equal(4, chain.Fact.Witnesses.Count);
    }

    [Fact]
    public void EndGridIsRemovedOnlyAfterTheWholeViewTrialImproves()
    {
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, Face(0, 1, grid: true), Face(100, 2), Face(2000, 3)), new XyBox(-5, -0.01, 2, 0.01));
        PlanGridRemoval.Result result = Run(chain);
        Assert.Equal([2L, 3L], result.Chains[0].Fact.Witnesses.Select(w => w.HostId));
        Assert.Equal(0, result.PerpendicularMm);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoPerpendicularMovementPreservesGrid(bool alongOnly)
    {
        PlanEvaluation.Chain chain = alongOnly
            ? Prepare(1, Face(0, 1), Face(3000, 2), Face(3030, 3, grid: true), Face(6000, 4))
            : Prepare(1, Face(0, 1), Face(2000, 2, grid: true), Face(4000, 3));
        PlanGridRemoval.Result result = Run(chain);
        Assert.Contains(result.Chains[0].Fact.Witnesses, w => w.Host == WitnessHost.Grid);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
    }

    [Fact]
    public void TwoReferencesKeepTheGridDespiteDisplacedText()
    {
        PlanEvaluation.Chain chain = WithObstacle(Prepare(1, Face(0, 1, grid: true), Face(100, 2)), new XyBox(-5, -0.01, 5, 0.01));
        PlanGridRemoval.Result result = Run(chain);
        Assert.Equal(2, result.Chains[0].Fact.Witnesses.Count);
        Assert.True(result.PerpendicularMm > 0);
    }

    [Fact]
    public void WorseWholeViewLayoutRejectsRemovalAndPreservesBaseline()
    {
        PlanEvaluation.Chain chain = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        PlanGridRemoval.Result result = PlanGridRemoval.Run([chain], TextLayoutPreparation<string>.Forecast,
            (_, kept, current) => WithObstacle(Retain(chain, kept), new XyBox(-100, -100, 100, 100)));
        Assert.Equal(chain.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(chain.Fact.Witnesses, result.Required[0].Witnesses);
        Assert.True(result.PerpendicularMm > 0);
        Assert.Equal(0, result.Key.U);
    }

    [Fact]
    public void AnotherChainsGridMeasurementsRemainRequired()
    {
        PlanEvaluation.Chain first = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        PlanEvaluation.Chain second = Prepare(2, Face(0, 10), Face(730, 3, grid: true), Face(4000, 11));
        second = second with { Fact = second.Fact with { PerpMm = 10000 }, AxesMm = [10000] };
        PlanEvaluation.Chain[] chains = [first, second];
        PlanGridRemoval.Result result = PlanGridRemoval.Run(chains, TextLayoutPreparation<string>.Forecast, (i, kept, current) => Retain(chains[i], kept));
        Assert.DoesNotContain(result.Required[0].Witnesses, w => w.Host == WitnessHost.Grid);
        Assert.Contains(result.Required[1].Witnesses, w => w.Host == WitnessHost.Grid);
        ChainFact changed = result.Required[1] with { Witnesses = [.. result.Required[1].Witnesses.Where(w => w.Host != WitnessHost.Grid)] };
        var audit = PlanVerification.VerifyMeasurements(result.Required, [result.Required[0], changed], 0);
        Assert.True(audit.MustRollback);
        Assert.Equal(2, audit.Lost.Length);
        ChainFact lostWall = result.Required[0] with { Witnesses = [result.Required[0].Witnesses[0], result.Required[0].Witnesses[2]] };
        Assert.True(PlanVerification.VerifyMeasurements(result.Required, [lostWall, result.Required[1]], 0).MustRollback);
    }

    [Fact]
    public void EveryGridUsesTheLastAcceptedWholeViewAndEnumerationDoesNotChooseTheResult()
    {
        PlanEvaluation.Chain first = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        PlanEvaluation.Chain second = Prepare(2, Face(0, 5), Face(700, 6), Face(730, 7, grid: true), Face(1430, 8));
        second = second with { Fact = second.Fact with { PerpMm = 10000 }, AxesMm = [10000] };
        PlanGridRemoval.Result Evaluate(PlanEvaluation.Chain[] chains)
        {
                return PlanGridRemoval.Run(chains, TextLayoutPreparation<string>.Forecast, (i, kept, current) => Retain(chains[i], kept));
        }
        PlanGridRemoval.Result normal = Evaluate([first, second]);
        PlanGridRemoval.Result reverse = Evaluate([second, first]);
        Assert.All(normal.Chains, chain => Assert.DoesNotContain(chain.Fact.Witnesses, w => w.Host == WitnessHost.Grid));
        Assert.Equal(normal.Chains.Select(c => c.Fact).OrderBy(c => c.TraceId).Select(c => string.Join(",", c.Witnesses)),
            reverse.Chains.Select(c => c.Fact).OrderBy(c => c.TraceId).Select(c => string.Join(",", c.Witnesses)));
        Assert.Equal(0, normal.PerpendicularMm);
        Assert.Equal(normal.PerpendicularMm, reverse.PerpendicularMm);
    }

    [Fact]
    public void PreparationCannotDropWallReferencesEvenWhenAnotherChainCoversTheirMeasurements()
    {
        PlanEvaluation.Chain first = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        PlanEvaluation.Chain second = Prepare(2, Face(0, 1), Face(700, 2), Face(1430, 4));
        second = second with { Fact = second.Fact with { PerpMm = 1000 }, AxesMm = [1000] };
        PlanGridRemoval.Result result = PlanGridRemoval.Run([first, second], TextLayoutPreparation<string>.Forecast,
            (_, kept, current) => first with { Fact = first.Fact with { Witnesses = [first.Fact.Witnesses[0]] } });
        Assert.Equal(first.Fact.Witnesses, result.Chains[0].Fact.Witnesses);
        Assert.Equal(first.Fact.Witnesses, result.Required[0].Witnesses);
    }

    [Fact]
    public void TwoGridsInOneChainKeepOriginalReferenceIndicesAndBothNewWallSegments()
    {
        PlanEvaluation.Chain chain = Prepare(1, Face(1460, 5, grid: true), Face(700, 2), Face(0, 1), Face(730, 3, grid: true), Face(1430, 4), Face(2160, 6));
        PlanGridRemoval.Result result = Run(chain);

        Assert.Equal([1, 2, 4, 5], result.References[0]);
        Assert.Equal([2L, 1L, 4L, 6L], result.Chains[0].Fact.Witnesses.Select(w => w.HostId));
        Assert.DoesNotContain(result.Required[0].Witnesses, w => w.Host == WitnessHost.Grid);
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(result.Required);
        Assert.Equal(3, required.Count);
        Assert.Contains(new PlanMeasure(true, 2, 700, 4, 1430), required);
        Assert.Contains(new PlanMeasure(true, 4, 1430, 6, 2160), required);
        Assert.Equal(0, result.PerpendicularMm);
        ChainFact lostWall = result.Required[0] with { Witnesses = [.. result.Required[0].Witnesses.Where(w => w.HostId != 4)] };
        PlanVerification.Measurements audit = PlanVerification.VerifyMeasurements(result.Required, [lostWall], 0);
        Assert.True(audit.MustRollback);
    }

    [Fact]
    public void UnsortedChainScoresStillMatchEachChainsLabelsForGridRemoval()
    {
        PlanEvaluation.Chain higherScore = Prepare(1, Face(0, 1), Face(700, 2), Face(730, 3, grid: true), Face(1430, 4));
        higherScore = higherScore with { Fact = higherScore.Fact with { Score = new DimLineScore(5, 0, double.PositiveInfinity) } };
        PlanEvaluation.Chain lowerScore = Prepare(2, Face(0, 5), Face(700, 6), Face(730, 7, grid: true), Face(1430, 8));
        lowerScore = lowerScore with
        {
            Fact = lowerScore.Fact with { PerpMm = 10000, Score = new DimLineScore(1, 0, double.PositiveInfinity) },
            AxesMm = [10000],
        };
        PlanEvaluation.Chain[] chains = [higherScore, lowerScore];

        PlanGridRemoval.Result result = PlanGridRemoval.Run(chains, TextLayoutPreparation<string>.Forecast, (i, kept, current) => Retain(chains[i], kept));

        Assert.All(result.Chains, chain => Assert.DoesNotContain(chain.Fact.Witnesses, w => w.Host == WitnessHost.Grid));
        Assert.Equal(0, result.PerpendicularMm);
    }
    private static PlanGridRemoval.Result Run(PlanEvaluation.Chain chain)
    {
        return PlanGridRemoval.Run([chain], TextLayoutPreparation<string>.Forecast, (_, kept, current) => Retain(chain, kept));
    }

    private static PlanEvaluation.Chain WithObstacle(PlanEvaluation.Chain chain, XyBox box)
    {
        var obstacles = new LabelObstacles([new LabelObstacle(LabelQuad.FromBox(box), "wall")]);
        var index = new PlanXyIndex(5);
        index.Add(0, box);
        return chain with { Obstacles = obstacles, ObstacleIndex = index };
    }
    private static WitnessFact Face(double along, long host, bool grid = false)
        => new(along, -100, 100, host, grid ? WitnessHost.Grid : WitnessHost.Crossing)
        {
            ReferenceKey = "face" + host,
            Weight = grid ? BoundaryWeight.Auxiliary : BoundaryWeight.Brickwork,
        };

    private static PlanEvaluation.Chain Prepare(int trace, params WitnessFact[] witnesses)
    {
        var fact = new ChainFact(0, false, 1, 0, 0, witnesses, 3000, trace);
        return new(fact, new LabelMetrics(0.1, 0.3), new LabelPoint(0, 1), 100, 1, [0], new LabelObstacles([]), new PlanXyIndex(5));
    }

    private static PlanEvaluation.Chain Retain(PlanEvaluation.Chain chain, int[] kept)
        => chain with { Fact = chain.Fact with { Witnesses = [.. kept.Select(i => chain.Fact.Witnesses[i])] } };
}
