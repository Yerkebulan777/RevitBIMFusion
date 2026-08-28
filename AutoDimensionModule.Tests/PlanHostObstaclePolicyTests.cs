using AutoDimensionModule.Services;
using GeometryUtils;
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
            new TopologyPoint(dimensionX, dimensionY),
            new TopologyPoint(wallX, wallY));

        Assert.Equal(expected, included);
    }

    [Fact]
    public void DiagonalColumnDoesNotMatchHorizontalDimension()
    {
        var dimension = new TopologyPoint(1, 0);
        double s = Math.Sqrt(0.5);

        bool included = LineDimensionWitness.IncludesHost(dimension, new TopologyPoint(s, s))
            || LineDimensionWitness.IncludesHost(dimension, new TopologyPoint(-s, s));

        Assert.False(included);
    }
}
