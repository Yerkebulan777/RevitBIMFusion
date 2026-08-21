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
    [InlineData(1, 4000, 1, 3, 500, 1, true)]
    [InlineData(3, 500, 1, 1, 4000, 1, false)]
    [InlineData(2, 1000, 1, 2, 2000, 1, true)]
    [InlineData(2, 2000, 1, 2, 1000, 1, false)]
    [InlineData(2, 1000, 10, 2, 1000, 20, true)]
    [InlineData(2, 1000, 20, 2, 1000, 10, false)]
    [InlineData(2, 1000, 10, 2, 1000, 10, false)]
    public void DuplicateKeepsMoreRoomsThenLongerThenLargerArea(
        int roomCount,
        double lengthMm,
        double roomAreaSum,
        int otherRoomCount,
        double otherLengthMm,
        double otherRoomAreaSum,
        bool expected) =>
        Assert.Equal(
            expected,
            RoomBoundaryCullPolicy.LosesByRoomsThenLengthThenArea(
                roomCount,
                lengthMm,
                roomAreaSum,
                otherRoomCount,
                otherLengthMm,
                otherRoomAreaSum));
}
