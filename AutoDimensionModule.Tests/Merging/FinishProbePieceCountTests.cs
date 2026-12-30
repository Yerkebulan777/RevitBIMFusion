using AutoDimensionModule.Settings;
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

    [Theory]
    [InlineData(0, 1000, 3, 3)]
    [InlineData(-500, 1000, 3, 3)]
    [InlineData(0, 1000, 1, 1)]
    [InlineData(-500, 1000, 1, 1)]
    [InlineData(500, 0, 3, 3)]
    [InlineData(300, 1000, 3, 3)]
    [InlineData(500, 1000, 3, 3)]
    [InlineData(1000, 1000, 3, 3)]
    [InlineData(1500, 1000, 3, 3)]
    [InlineData(2000, 1000, 3, 3)]
    [InlineData(2500, 1000, 3, 3)]
    [InlineData(3000, 1000, 3, 3)]
    [InlineData(3500, 1000, 3, 4)]
    [InlineData(4000, 1000, 3, 4)]
    [InlineData(4500, 1000, 3, 5)]
    [InlineData(5000, 1000, 3, 5)]
    public void PieceCountEnforcesMinimumCount(double lengthMm, double stepMm, int minCount, int expected)
        => Assert.Equal(expected, DimensionThresholds.CalculateProbePieceCount(lengthMm, stepMm, minCount));

    [Fact]
    public void PieceCountIsMonotonicallyNonDecreasing()
    {
        int previous = DimensionThresholds.CalculateProbePieceCount(0, 1000, DimensionThresholds.MinAlongDepthProbeCount);
        Assert.Equal(DimensionThresholds.MinAlongDepthProbeCount, previous);

        for (double length = 0; length <= 10000; length += 50)
        {
            int current = DimensionThresholds.CalculateProbePieceCount(length, 1000, DimensionThresholds.MinAlongDepthProbeCount);
            Assert.True(current >= previous, $"Monotonicity failed at length {length}: {current} < {previous}");
            Assert.True(current >= DimensionThresholds.MinAlongDepthProbeCount);
            previous = current;
        }
    }

    [Fact]
    public void PieceCountHandlesNanInfinityAndNonPositiveMinCountSafely()
    {
        Assert.Equal(3, DimensionThresholds.CalculateProbePieceCount(double.NaN, 1000, 3));
        Assert.Equal(3, DimensionThresholds.CalculateProbePieceCount(1000, double.NaN, 3));
        Assert.Equal(3, DimensionThresholds.CalculateProbePieceCount(double.PositiveInfinity, double.PositiveInfinity, 3));
        Assert.Equal(int.MaxValue, DimensionThresholds.CalculateProbePieceCount(double.PositiveInfinity, 1000, 3));
        Assert.Equal(1, DimensionThresholds.CalculateProbePieceCount(500, 1000, 0));
        Assert.Equal(1, DimensionThresholds.CalculateProbePieceCount(500, 1000, -5));
    }
}
