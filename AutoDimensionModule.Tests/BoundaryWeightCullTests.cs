using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class BoundaryWeightCullTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 75)]
    [InlineData((int)BoundaryWeight.RoomHole, 150)]
    [InlineData((int)BoundaryWeight.Brickwork, 300)]
    [InlineData((int)BoundaryWeight.Auxiliary, 500)]
    public void CullLengthFollowsWeight(int weight, double expectedMm)
    {
        Assert.Equal(expectedMm, ((BoundaryWeight)weight).GetMinLengthMm());
    }
}
