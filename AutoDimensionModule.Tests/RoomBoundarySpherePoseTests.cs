using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomBoundarySpherePoseTests
{
    private const double FtPerMm = 1.0 / 304.8;

    private static double Ft(double mm) => mm * FtPerMm;

    [Fact]
    public void CenterShiftsMidpointOutward()
    {
        (double x, double y, double z) = RoomBoundarySpherePose.Center(
            midX: 0,
            midY: 0,
            outwardX: 0,
            outwardY: 1,
            levelZ: 10,
            outwardOffset: Ft(DimensionThresholds.BoundaryIdSphereOutwardMm));

        Assert.Equal(0, x, 6);
        Assert.Equal(Ft(50), y, 6);
        Assert.Equal(10, z, 6);
    }

    [Fact]
    public void CenterNormalizesNonUnitOutward()
    {
        (double x, double y, _) = RoomBoundarySpherePose.Center(
            0, 0, 0, 4, levelZ: 0, Ft(50));

        Assert.Equal(0, x, 6);
        Assert.Equal(Ft(50), y, 6);
    }

    [Fact]
    public void CenterKeepsXyAndLevelZWhenOutwardIsZero()
    {
        (double x, double y, double z) = RoomBoundarySpherePose.Center(
            3, 4, 0, 0, levelZ: 1, Ft(50));

        Assert.Equal(3, x, 6);
        Assert.Equal(4, y, 6);
        Assert.Equal(1, z, 6);
    }
}
