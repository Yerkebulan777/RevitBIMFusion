using ClashWorksModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ClashOpeningSizingTests
{
    [Fact]
    public void WallTaskSnapsBelowRequiredSillAndIncreasesHeightToKeepCoverage()
    {
        var required = new Box3D(0, 101, -10, 45, 151, 10);
        Box3D result = ClashOpeningSizing.Size(required, 3, 50, 10, isWall: true);

        Assert.Equal(new Box3D(-2.5, 93, -10, 47.5, 193, 10), result);
    }

    [Fact]
    public void FloorTaskSnapsAboveRequiredTopAndKeepsItsBottom()
    {
        var required = new Box3D(0, 0, -50, 45, 30, 173);
        Box3D result = ClashOpeningSizing.Size(required, 0, 50, 10, isWall: false);

        Assert.Equal(new Box3D(-2.5, -10, -50, 47.5, 40, 180), result);
    }

    [Fact]
    public void ZeroElevationStepKeepsTheOriginalFloorDepth()
    {
        var required = new Box3D(0, 0, -50, 45, 30, 173);
        Box3D result = ClashOpeningSizing.Size(required, 0, 50, 0, isWall: false);

        Assert.Equal(new Box3D(-2.5, -10, -50, 47.5, 40, 173), result);
    }
}
