using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class FinishProbePieceCountTests
{
    [Theory]
    [InlineData(2210, 1000, 2)]
    [InlineData(1500, 1000, 2)]
    [InlineData(1499, 1000, 1)]
    [InlineData(1000, 1000, 1)]
    [InlineData(2500, 1000, 3)]
    [InlineData(2210, 0, 1)]
    public void PieceCountSplitsLongChordNearStep(double lengthMm, double stepMm, int expected)
        => Assert.Equal(expected, DimensionThresholds.CalculateProbePieceCount(lengthMm, stepMm));
}
