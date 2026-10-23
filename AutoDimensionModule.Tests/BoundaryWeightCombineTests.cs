using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class BoundaryWeightCombineTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.RoomHole, (int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork)]
    [InlineData((int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.RoomHole, (int)BoundaryWeight.Auxiliary)]
    [InlineData((int)BoundaryWeight.RoomHole, (int)BoundaryWeight.Insulation, (int)BoundaryWeight.Insulation)]
    [InlineData((int)BoundaryWeight.RoomHole, (int)BoundaryWeight.RoomHole, (int)BoundaryWeight.RoomHole)]
    [InlineData((int)BoundaryWeight.Invisible, (int)BoundaryWeight.RoomHole, (int)BoundaryWeight.RoomHole)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.Brickwork)]
    [InlineData((int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.Invisible, (int)BoundaryWeight.Auxiliary)]
    public void PairIgnoresRoomHoleAgainstVisibleWeight(int left, int right, int expected)
    {
        var l = (BoundaryWeight)left;
        var r = (BoundaryWeight)right;
        Assert.Equal((BoundaryWeight)expected, l.ChooseHigherPriority(r));
        Assert.Equal((BoundaryWeight)expected, r.ChooseHigherPriority(l));
    }

    [Fact]
    public void ListDoesNotDependOnOrder()
    {
        BoundaryWeight[] weights = [BoundaryWeight.Invisible, BoundaryWeight.RoomHole, BoundaryWeight.Auxiliary];
        Assert.Equal(BoundaryWeight.Auxiliary, weights.ChooseHigherPriority());
        Assert.Equal(BoundaryWeight.Auxiliary, Enumerable.Reverse(weights).ChooseHigherPriority());
    }
}
