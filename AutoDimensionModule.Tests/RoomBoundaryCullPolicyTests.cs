using AutoDimensionModule.Core;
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

    [Fact]
    public void WeightMinLengthsMatchStage07Table()
    {
        Assert.Equal(50, DimensionThresholds.InsulationMinLengthMm);
        Assert.Equal(150, DimensionThresholds.WallMinLengthMm);
        Assert.Equal(300, DimensionThresholds.FinishMinLengthMm);
        Assert.Equal(500, DimensionThresholds.RoomHoleMinLengthMm);
        Assert.Equal(5000, DimensionThresholds.AuxiliaryMinLengthMm);
    }

    [Theory]
    [InlineData(149, 150, true)]
    [InlineData(150, 150, false)]
    [InlineData(299, 300, true)]
    [InlineData(300, 300, false)]
    [InlineData(499, 500, true)]
    [InlineData(500, 500, false)]
    [InlineData(4999, 5000, true)]
    [InlineData(5000, 5000, false)]
    [InlineData(1, double.PositiveInfinity, true)]
    public void WeightCullDropsBelowMinLength(double lengthMm, double minLengthMm, bool expected) =>
        Assert.Equal(expected, RoomBoundaryCullPolicy.ShouldCullByWeight(lengthMm, minLengthMm));
}
