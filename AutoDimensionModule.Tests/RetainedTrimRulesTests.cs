using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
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
        ChainFact chain = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 0, 1000, 2000, 4000);

        var span = DimensionChainRequests.FindRetainedExtent(chain, [a, b, c, d], -500, 4500);

        Assert.Equal((min, max), span!.Value);
    }

    [Theory]
    [InlineData(1000, 299, true)]
    [InlineData(1000, 300, false)]
    [InlineData(1000, 301, false)]
    [InlineData(299, 299, false)]
    public void OnlyShortenedLinesBelowThreeHundredMillimetresAreDropped(double originalMm, double retainedMm, bool dropped)
    {
        Assert.Equal(dropped, FaceKeepRules.IsShortenedBelowMinimum(
            RevitUtils.Helpers.UnitManager.MmToFoot(originalMm), RevitUtils.Helpers.UnitManager.MmToFoot(retainedMm)));
    }

    [Fact]
    public void EmptyRetainedMaskRemovesLine()
    {
        ChainFact chain = Chain(0, -500, 10, 1, BoundaryWeight.Brickwork, 1000, 2000);

        Assert.Null(DimensionChainRequests.FindRetainedExtent(chain, [false, false], 500, 2500));
    }

    private static ChainFact Chain(long id, double perp, double textWidth, int rooms, BoundaryWeight weight, params double[] positions)
        => new(id, rooms == 0, 1, 0, perp,
            [.. positions.Select(p => new WitnessFact(p, -100, 100, 10, WitnessHost.Along))],
            [new LabelFact(textWidth, 250, false)], 3000, string.Empty, 0,
            Score: DimLineScore.Calculate(3000, null, DimensionReferenceDensity.MeasureSpacing(positions)))
        {
            RoomCount = rooms,
            Weight = weight,
        };
}
