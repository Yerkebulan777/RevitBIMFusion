using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineMinimumOffsetTests
{
    [Fact]
    public void ResolveMovesAveragedLineToGreatestRequiredMinimumOffset()
    {
        double resolved = RoomLineMinimumOffset.Resolve(
            450,
            [new RoomLineMinimumOffset.Constraint(0, 500), new RoomLineMinimumOffset.Constraint(300, 500)]);

        Assert.Equal(550, resolved);
    }

    [Fact]
    public void ResolveKeepsAveragedLineWhenEveryMinimumOffsetIsMet()
    {
        double resolved = RoomLineMinimumOffset.Resolve(
            600,
            [new RoomLineMinimumOffset.Constraint(0, 500), new RoomLineMinimumOffset.Constraint(300, 500)]);

        Assert.Equal(600, resolved);
    }
}
