using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineMinimumOffsetTests
{
    [Fact]
    public void ResolveMovesAveragedLineToGreatestRequiredMinimumOffset()
    {
        double resolved = RoomLineMerger.ResolveMinimumOffset(
            450,
            [new RoomLineMerger.MinimumOffsetConstraint(0, 500), new RoomLineMerger.MinimumOffsetConstraint(300, 500)]);

        Assert.Equal(550, resolved);
    }

    [Fact]
    public void ResolveKeepsAveragedLineWhenEveryMinimumOffsetIsMet()
    {
        double resolved = RoomLineMerger.ResolveMinimumOffset(
            600,
            [new RoomLineMerger.MinimumOffsetConstraint(0, 500), new RoomLineMerger.MinimumOffsetConstraint(300, 500)]);

        Assert.Equal(600, resolved);
    }
}
