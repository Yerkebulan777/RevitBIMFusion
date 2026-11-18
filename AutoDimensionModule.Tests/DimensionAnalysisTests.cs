using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionAnalysisTests
{
    private const long CommonWall = 10;

    [Fact]
    public void DistantChainsOrFacesSixtyMillimetresAlongAreNotDuplicates()
    {
        ChainFact near = Horizontal(1, -500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact far = Horizontal(2, 9500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact otherWall = Horizontal(3, 500, Labels(1, 500), Witness(1060, -100, 100, 99, WitnessHost.Along), Witness(2060, -100, 100, 99, WitnessHost.Along));

        ChainFact[] chains = [near, far, otherWall];

        Assert.All(chains, chain => Assert.All(chains.Where(other => other != chain), other => Assert.Null(FindNeighbourDuplicate(chain, other))));
    }

    [Fact]
    public void DuplicateBeyondNeighbourThresholdIsReportedAsDiagnostic()
    {
        ChainFact first = Horizontal(1, 0, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact second = Horizontal(2, 4000, Labels(1, 500), Jamb(1000), Jamb(2000));

        Assert.False(DimensionAnalysis.AreNeighboringChains(first, second));
        Assert.Equal((2, DuplicateKind.Opening), DimensionAnalysis.FindDuplicateWitnesses(first, second));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(29.4, true)]
    [InlineData(30, false)]
    [InlineData(31, false)]
    public void NearWitnessesAreFacesCloserThanMaxGap(double gapMm, bool near)
    {
        ChainFact chain = Horizontal(1, 0, Labels(1, 500), Jamb(0), Jamb(1000), Jamb(1000 + gapMm), Jamb(3000));

        Assert.Equal(near, DimensionAnalysis.HasNearWitnesses(chain, 30));
    }

    [Theory]
    [InlineData(20, 20, false)] // two sides of a 20 mm wall: a real segment
    [InlineData(20, 10, true)] // gap differs from thickness: faces too close
    [InlineData(0, 0, true)] // unknown thickness: stays near
    public void NearWitnessesSkipTwoSidesOfOneThinWall(double thicknessMm, double gapMm, bool near)
    {
        ChainFact chain = Horizontal(1, 0, Labels(1, 500), Jamb(0), Jamb(1000) with { ThicknessMm = thicknessMm },
            Jamb(1000 + gapMm) with { ThicknessMm = thicknessMm }, Jamb(3000));

        Assert.Equal(near, DimensionAnalysis.HasNearWitnesses(chain, 30));
    }

    [Fact]
    public void SharedWallCrossingBothLinesIsDuplicate()
    {
        ChainFact first = Horizontal(1, -500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(1000, -3000, -100, 2, WitnessHost.Crossing));
        ChainFact second = Horizontal(2, 500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(3000, 100, 3000, 5, WitnessHost.Crossing));

        Assert.Equal((1, DuplicateKind.Partial), DimensionAnalysis.FindDuplicateWitnesses(first, second));
    }

    [Fact]
    public void FacesOfElementsCrossingLinesAreStillDuplicates()
    {
        ChainFact[] chains = [.. OpeningPair().Select(chain => chain with
        {
            Witnesses = [.. chain.Witnesses.Select(witness => witness with { CrossesLine = true })],
        })];

        Assert.NotNull(FindNeighbourDuplicate(chains[0], chains[1]));
        Assert.NotNull(FindNeighbourDuplicate(chains[1], chains[0]));
    }

    [Fact]
    public void NearbyWitnessIsMatchedOnlyToTheClosestFace()
    {
        ChainFact first = Horizontal(0, -500, Labels(1, 500), Jamb(0), Jamb(1000), Jamb(1025), Jamb(2000));
        ChainFact second = Horizontal(1, 500, Labels(1, 500), Jamb(-500), Jamb(1010), Jamb(3000));

        Assert.Equal(1, DimensionAnalysis.FindDuplicateIndex(first, 1, second));
        Assert.Equal(-1, DimensionAnalysis.FindDuplicateIndex(first, 2, second));
    }

    [Fact]
    public void CountsWitnessCrossings()
    {
        ChainFact outer = Horizontal(1, 0, Labels(2, 500),
            Witness(0, -3000, -1000, 1, WitnessHost.Crossing),
            Witness(2000, -3000, -1000, 2, WitnessHost.Crossing),
            Witness(4000, -3000, -1000, 3, WitnessHost.Crossing));
        ChainFact inner = Horizontal(2, -500, Labels(1, 500),
            Witness(1000, -3000, -1000, 4, WitnessHost.Crossing),
            Witness(3000, -3000, -1000, 5, WitnessHost.Crossing));

        ChainFact vertical = new(3, false, 0, 1, -2500,
            [Witness(-1000, -3000, -2600, 6, WitnessHost.Crossing), Witness(1000, -3000, -2600, 7, WitnessHost.Crossing)],
            Labels(1, 500), 3000, "2", 10);

        ChainFact[] chains = [outer, inner, vertical];

        Assert.Equal(0, CountWitnessCrossings(chains, 0));
        Assert.Equal(1, CountWitnessCrossings(chains, 1));
    }

    [Theory]
    [InlineData(15, 0)]
    [InlineData(16, 1)]
    [InlineData(20, 1)]
    public void CrossingLookupUsesTheSharedFaceTolerance(double shift, int expected)
    {
        ChainFact chain = Horizontal(1, -750, Labels(1, 500), Jamb(0), Jamb(1000), Jamb(4000));
        ChainFact other = Horizontal(2, -500, Labels(1, 500), Witness(1000 + shift, -3000, -1000, 4, WitnessHost.Crossing));
        Assert.Equal(expected, DimensionAnalysis.CountWitnessCrossings(chain, other, parallel: true));
    }

    private static ChainFact[] OpeningPair() =>
    [
        Horizontal(1, -500, Labels(3, 2000),
            Witness(0, -3000, -100, 1, WitnessHost.Crossing),
            Jamb(1000),
            Jamb(2000),
            Witness(4000, -3000, -100, 2, WitnessHost.Crossing)),
        Horizontal(2, 500, Labels(3, 500),
            Witness(500, 100, 3000, 3, WitnessHost.Crossing),
            Jamb(1000),
            Jamb(2000),
            Witness(3000, 100, 3000, 4, WitnessHost.Crossing)) with
        { Score = new DimLineScore(1, 0.5, 1000) { MeanDensity = 1 } },
    ];

    private static (int Count, DuplicateKind Kind)? FindNeighbourDuplicate(ChainFact chain, ChainFact other)
        => DimensionAnalysis.AreNeighboringChains(chain, other) ? DimensionAnalysis.FindDuplicateWitnesses(chain, other) : null;

    private static int CountWitnessCrossings(ChainFact[] chains, int index)
        => chains.Where(other => other != chains[index])
            .Sum(other => DimensionAnalysis.CountWitnessCrossings(chains[index], other, DimensionAnalysis.IsParallel(chains[index], other)));

    private static ChainFact Horizontal(long id, double perpMm, LabelFact[] labels, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, labels, 3000, "1", 10,
            Score: DimLineScore.Calculate(3000, null, DimensionReferenceDensity.MeasureSpacing([.. witnesses.Select(static witness => witness.AlongMm)])));

    private static WitnessFact Jamb(double alongMm) => Witness(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Witness(double alongMm, double perpMin, double perpMax, long host, WitnessHost kind)
        => new(alongMm, perpMin, perpMax, host, kind);

    private static LabelFact[] Labels(int count, double widthMm)
        => [.. Enumerable.Range(0, count).Select(_ => new LabelFact(widthMm, 250, false))];
}
