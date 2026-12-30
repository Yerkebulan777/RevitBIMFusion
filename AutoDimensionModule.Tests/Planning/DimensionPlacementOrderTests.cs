using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionPlacementOrderTests
{
    [Fact]
    public void PlacementOrderUsesAscendingScoreAcrossPerimeterAndRoomsAndKeepsTiesStable()
    {
        ChainFact Chain(int id, bool perimeter, double score) =>
            new(id, perimeter, 1, 0, 0, [], 0, Score: new DimLineScore(score, 0, double.PositiveInfinity));
        ChainFact[] lines = [Chain(0, true, 3), Chain(1, true, 1), Chain(2, false, -1), Chain(3, false, 1)];
        Assert.Equal(new[] { 2, 1, 3, 0 }, DimensionAnalysis.PlacementOrder(lines));
    }

    [Fact]
    public void PlacementOrderTreatsNullScoreAsZeroAndPreservesRelativeOrder()
    {
        ChainFact Chain(int id, double? score) =>
            new(id, false, 1, 0, 0, [], 0,
                Score: score is double s ? new DimLineScore(s, 0, double.PositiveInfinity, CollisionCount: 0) : null);
        ChainFact[] lines = [Chain(0, 1), Chain(1, null), Chain(2, -1), Chain(3, 0)];
        // DensityStepMm = infinity scores StepDensity +1, so Chain(2) total -1+1 = 0 ties with the null-scored Chain(1)
        // and keeps its relative order; ascending totals put Chain(3) (0+1) before Chain(0) (1+1).
        Assert.Equal(new[] { 1, 2, 3, 0 }, DimensionAnalysis.PlacementOrder(lines));
    }
}
