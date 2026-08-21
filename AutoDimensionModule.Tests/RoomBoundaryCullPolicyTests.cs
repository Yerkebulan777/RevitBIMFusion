using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomBoundaryCullPolicyTests
{
    [Theory]
    [InlineData(5000, true)]
    [InlineData(5001, false)]
    public void SharedDuplicateCullStopsAboveFiveMeters(double lengthMm, bool expected) =>
        Assert.Equal(expected, RoomBoundaryCullPolicy.ShouldCullSharedDuplicate(lengthMm));

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void NestedOffsetGapStopsAboveFiveHundredMm(double gapMm, bool expected) =>
        Assert.Equal(expected, RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(gapMm));

    [Theory]
    [InlineData(1, 4000, 3, 500, true)]
    [InlineData(3, 500, 1, 4000, false)]
    [InlineData(2, 1000, 2, 2000, true)]
    [InlineData(2, 2000, 2, 1000, false)]
    [InlineData(2, 1000, 2, 1000, false)]
    public void DuplicateKeepsMoreRoomsThenLonger(
        int roomCount,
        double lengthMm,
        int otherRoomCount,
        double otherLengthMm,
        bool expected) =>
        Assert.Equal(expected, RoomBoundaryCullPolicy.LosesByRoomsThenLength(roomCount, lengthMm, otherRoomCount, otherLengthMm));
}
