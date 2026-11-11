using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class BoundaryWeightCullTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, true, 75)]
    [InlineData((int)BoundaryWeight.Insulation, false, 75)]
    [InlineData((int)BoundaryWeight.RoomHole, true, 150)]
    [InlineData((int)BoundaryWeight.RoomHole, false, 150)]
    [InlineData((int)BoundaryWeight.Brickwork, true, 250)]
    [InlineData((int)BoundaryWeight.Brickwork, false, 250)]
    [InlineData((int)BoundaryWeight.Auxiliary, true, 500)]
    [InlineData((int)BoundaryWeight.Auxiliary, false, 500)]
    public void AllLinesHaveSameCullLengthRegardlessOfDirection(int weight, bool cardinal, double expectedMm)
    {
        var boundaryWeight = (BoundaryWeight)weight;
        Assert.Equal(expectedMm, boundaryWeight.GetMinLengthMm());
        Assert.Equal(expectedMm, boundaryWeight.GetMinLengthMm(cardinal));
    }
}
