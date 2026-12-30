using AutoDimensionModule.Dimensions;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanHostObstaclePolicyTests
{
    [Theory]
    [InlineData(1, 0, 1, 0, true)]
    [InlineData(1, 0, 0, 1, true)]
    [InlineData(1, 0, 1, 1, false)]
    [InlineData(1, 0, 0, 0, false)]
    public void HostParticipatesOnlyWhenParallelOrPerpendicular(
        double dimensionX, double dimensionY, double wallX, double wallY, bool expected)
    {
        bool included = LineDimensionWitness.IncludesHost(
            new XYZ(dimensionX, dimensionY, 0),
            new XYZ(wallX, wallY, 0));

        Assert.Equal(expected, included);
    }
}
