using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineExtensionPolicyTests
{
    [Theory]
    [InlineData(10d, 5d, 5d)]
    [InlineData(10d, 5.001d, 0d)]
    [InlineData(10d, null, 0d)]
    public void ResolveWallReachRespectsHalfOfMergedLine(double lineLength, double? wallFaceDistance, double expected)
    {
        Assert.Equal(expected, RoomLineExtensionPolicy.ResolveWallReach(lineLength, wallFaceDistance));
    }
}
