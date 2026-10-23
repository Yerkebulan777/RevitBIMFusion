using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanCoverageTests
{
    [Fact]
    public void MeasuresAreAdjacentSupportPairsAlongEachChain()
    {
        ChainFact horizontal = Chain(1, 0, Face(400, 2), Face(0, 1), Face(200, 3));
        ChainFact vertical = Chain(0, 1, Face(0, 1), Face(500, 4));
        ChainFact single = Chain(1, 0, Face(900, 5));

        HashSet<PlanMeasure> measures = PlanCoverage.CollectMeasuredPairs([horizontal, vertical, single]);

        Assert.Equal(3, measures.Count);
        Assert.Contains(new PlanMeasure(true, 1, 0, 3, 200), measures);
        Assert.Contains(new PlanMeasure(true, 3, 200, 2, 400), measures);
        Assert.Contains(new PlanMeasure(false, 1, 0, 4, 500), measures);
    }

    [Fact]
    public void OwnerChangeKeepingPairsLosesNothing()
    {
        HashSet<PlanMeasure> r0 = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(300, 2))]);
        HashSet<PlanMeasure> moved = PlanCoverage.CollectMeasuredPairs([Chain(1, 0), Chain(1, 0, Face(300, 2), Face(0, 1), Face(800, 3))]);

        Assert.Empty(PlanCoverage.FindLostMeasures(r0, moved));
    }

    [Fact]
    public void SameCountWithReplacedMeasureIsLost()
    {
        HashSet<PlanMeasure> r0 = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(300, 2), Face(600, 3))]);
        HashSet<PlanMeasure> moved = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(600, 3), Face(900, 4))]);

        Assert.Equal(r0.Count, moved.Count);
        Assert.Equal([new PlanMeasure(true, 1, 0, 2, 300), new PlanMeasure(true, 2, 300, 3, 600)], PlanCoverage.FindLostMeasures(r0, moved));
    }

    [Fact]
    public void IntermediateSupportSplittingMeasureIsLost()
    {
        HashSet<PlanMeasure> r0 = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(625, 2))]);
        HashSet<PlanMeasure> split = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(200, 3), Face(625, 2))]);

        Assert.Equal([new PlanMeasure(true, 1, 0, 2, 625)], PlanCoverage.FindLostMeasures(r0, split));
    }

    [Fact]
    public void LeaveOneOutAfterNewDimensionLosesBothAdjacentMeasures()
    {
        HashSet<PlanMeasure> r0 = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(300, 2), Face(600, 3))]);
        HashSet<PlanMeasure> landed = PlanCoverage.CollectMeasuredPairs([Chain(1, 0, Face(0, 1), Face(600, 3))]);

        Assert.Equal([new PlanMeasure(true, 1, 0, 2, 300), new PlanMeasure(true, 2, 300, 3, 600)], PlanCoverage.FindLostMeasures(r0, landed));
    }

    [Fact]
    public void ExplainNamesR0ChainAndFactNeighboursOfEachFace()
    {
        ChainFact before = Chain(1, 0, Face(0, 1), Face(300, 2)) with { TraceId = 663 };
        ChainFact after = Chain(1, 0, Face(0, 1), Face(150, 3), Face(300, 2)) with { TraceId = 666 };
        PlanMeasure lost = Assert.Single(PlanCoverage.FindLostMeasures(PlanCoverage.CollectMeasuredPairs([before]), PlanCoverage.CollectMeasuredPairs([after])));

        Assert.Equal("H 1@0–2@300: R0 #663; fact: 1@0 in #666 [none | 3@150]; 2@300 in #666 [3@150 | none]", PlanCoverage.DescribeLostMeasure(lost, [before], [after]));
        Assert.Equal("H 1@0–2@300: R0 #663; fact: 1@0 none; 2@300 none", PlanCoverage.DescribeLostMeasure(lost, [before], []));
    }

    private static ChainFact Chain(double dx, double dy, params WitnessFact[] witnesses)
        => new(0, false, dx, dy, 0, witnesses, [], 3000, string.Empty, 0);

    private static WitnessFact Face(double alongMm, long host) => new(alongMm, -100, 100, host, WitnessHost.Crossing);
}
