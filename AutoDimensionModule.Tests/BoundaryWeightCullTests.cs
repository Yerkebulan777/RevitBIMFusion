using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class BoundaryWeightCullTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, true, 50)]
    [InlineData((int)BoundaryWeight.Insulation, false, 100)]
    [InlineData((int)BoundaryWeight.RoomHole, true, 150)]
    [InlineData((int)BoundaryWeight.RoomHole, false, 300)]
    [InlineData((int)BoundaryWeight.Brickwork, true, 300)]
    [InlineData((int)BoundaryWeight.Brickwork, false, 600)]
    [InlineData((int)BoundaryWeight.Auxiliary, true, 500)]
    [InlineData((int)BoundaryWeight.Auxiliary, false, 1000)]
    [InlineData((int)BoundaryWeight.Invisible, true, 5000)]
    [InlineData((int)BoundaryWeight.Invisible, false, 10000)]
    public void DiagonalCullLengthIsTwiceTheAxis(int weight, bool cardinal, double expectedMm)
    {
        Assert.Equal(expectedMm, ((BoundaryWeight)weight).MinLengthMm(cardinal));
    }
}
