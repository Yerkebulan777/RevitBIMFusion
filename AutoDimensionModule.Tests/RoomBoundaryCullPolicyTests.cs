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
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void NestedOffsetGapStopsAboveOneMeter(double gapMm, bool expected) =>
        Assert.Equal(expected, RoomBoundaryCullPolicy.IsNestedOffsetGapAllowed(gapMm));
}
