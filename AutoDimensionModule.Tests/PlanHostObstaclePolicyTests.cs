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
    public void WallParticipatesOnlyWhenParallelOrPerpendicular(
        double dimensionX, double dimensionY, double wallX, double wallY, bool expected)
    {
        bool included = PlanHostObstaclePolicy.IncludesWall(
            new TopologyPoint(dimensionX, dimensionY),
            new TopologyPoint(wallX, wallY));

        Assert.Equal(expected, included);
    }
}
