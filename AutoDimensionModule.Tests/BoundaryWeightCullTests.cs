using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class BoundaryWeightCullTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, true, 50)]
    [InlineData((int)BoundaryWeight.Insulation, false, 100)]
    [InlineData((int)BoundaryWeight.RoomHole, true, 100)]
    [InlineData((int)BoundaryWeight.RoomHole, false, 200)]
    [InlineData((int)BoundaryWeight.Brickwork, true, 200)]
    [InlineData((int)BoundaryWeight.Brickwork, false, 400)]
    [InlineData((int)BoundaryWeight.Auxiliary, true, 300)]
    [InlineData((int)BoundaryWeight.Auxiliary, false, 600)]
    [InlineData((int)BoundaryWeight.Invisible, true, 3000)]
    [InlineData((int)BoundaryWeight.Invisible, false, 6000)]
    public void DiagonalCullLengthIsTwiceTheAxis(int weight, bool cardinal, double expectedMm)
    {
        Assert.Equal(expectedMm, ((BoundaryWeight)weight).MinLengthMm(cardinal));
    }
}
