using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineExtensionPolicyTests
{
    [Theory]
    [InlineData(10d, 10d, 10d)]
    [InlineData(10d, 10.001d, 0d)]
    [InlineData(10d, null, 0d)]
    public void ResolveWallReachRespectsMaxReach(double maxReach, double? wallFaceDistance, double expected) => Assert.Equal(expected, RoomLineExtensionPolicy.ResolveWallReach(wallFaceDistance, maxReach));
}
