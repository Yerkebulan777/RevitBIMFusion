using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RetainedTrimRulesTests
{
    [Theory]
    [InlineData(false, true, true, false, 900, 2100)]
    [InlineData(false, true, true, true, 900, 4500)]
    [InlineData(true, true, true, false, -500, 2100)]
    [InlineData(true, false, true, true, -500, 4500)]
    [InlineData(false, false, true, false, 1900, 2100)]
    public void RemovedEndsTrimToRemainingFaceWithHundredMillimetreTail(bool a, bool b, bool c, bool d, double min, double max)
    {
        ChainFact chain = Chain(0, -500, 0, 1000, 2000, 4000);

        var span = DimensionChainRequests.FindRetainedExtent(chain, [a, b, c, d], -500, 4500);

        Assert.Equal((min, max), span!.Value);
    }

    [Theory]
    [InlineData(new double[] { 0, 200, 500 }, true)]
    [InlineData(new double[] { 0, 300 }, true)]
    [InlineData(new double[] { 0, 301 }, false)]
    [InlineData(new double[] { 0, 200, 501 }, false)]
    public void OnlyLinesWithAllSegmentsAtMostThreeHundredMmAreShort(double[] positions, bool shortOnly)
    {
        ChainFact chain = Chain(0, -500, positions);
        int[] order = [.. Enumerable.Range(0, chain.Witnesses.Count)];

        Assert.Equal(shortOnly, FaceKeepRules.HasOnlyShortSegments(chain, order));
    }

    [Fact]
    public void EmptyRetainedMaskRemovesLine()
    {
        ChainFact chain = Chain(0, -500, 1000, 2000);

        Assert.Null(DimensionChainRequests.FindRetainedExtent(chain, [false, false], 500, 2500));
    }

    private static ChainFact Chain(long id, double perp, params double[] positions)
        => new(id, false, 1, 0, perp,
            [.. positions.Select(p => new WitnessFact(p, -100, 100, 10, WitnessHost.Along))],
            3000,
            Score: DimLineScore.Calculate(3000, null, DimensionReferenceDensity.MeasureSpacing(positions)));
}
