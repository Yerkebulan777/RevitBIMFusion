using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomOffsetTests
{
    [Theory]
    [InlineData(4.9, 6000, 0)]
    [InlineData(5, 1600, 0)]
    [InlineData(5.1, 1500, 0)]
    [InlineData(5.1, 1501, 50)]
    [InlineData(10, 4000, 50)]
    [InlineData(10.1, 3000, 50)]
    [InlineData(10.1, 3001, 100)]
    [InlineData(15, 6000, 100)]
    [InlineData(15.1, 5000, 100)]
    [InlineData(15.1, 5001, 150)]
    [InlineData(20, int.MaxValue, 0)]
    public void GapCorrectionTakesHighestTierWhenAreaAndGapBothExceed(double areaM2, int wallGapMm, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetGapCorrectionMm(areaM2, wallGapMm));
    }

    [Theory]
    [InlineData(999, -150)]
    [InlineData(1000, 0)]
    [InlineData(1500, 0)]
    public void ShortLineShiftsLessOnlyBelowThreshold(double lengthMm, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetShortLineMm(lengthMm));
    }

    [Fact]
    public void BaseOffsetDependsOnlyOnSide()
    {
        Assert.Equal(500, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: 1, inwardNormalY: 0));
        Assert.Equal(500, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: 0, inwardNormalY: -1));
        Assert.Equal(250, DimensionThresholds.ResolveRoomOffsetMm(inwardNormalX: -1, inwardNormalY: 0));
    }

    [Theory]
    [InlineData(-1, -1e-9, 250)]
    [InlineData(1e-9, 1, 250)]
    [InlineData(-1, -5e-6, 250)]
    [InlineData(2e-5, 1, 500)]
    [InlineData(-1, -1e-3, 500)]
    [InlineData(0.7071, 0.7071, 500)]
    [InlineData(-0.7071, 0.7071, 250)]
    [InlineData(-0.7071, -0.7071, 500)]
    [InlineData(0.7071, -0.7071, 500)]
    public void SideFollowsNormalAndIgnoresNoiseBelowTolerance(double x, double y, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetMm(x, y));
    }

    // Причина сдвига в логе: база всегда, нулевые поправки не пишутся.
    [Fact]
    public void OffsetReasonNamesBaseAndNonZeroCorrections()
    {
        Assert.Equal("(база250)", DimLineLogText.OffsetWhy(250, 0, 0, 0));
        Assert.Equal("(база500+зазор150+форма100)", DimLineLogText.OffsetWhy(500, 150, 100, 0));
        Assert.Equal("(база250+зазор50-короткая150)", DimLineLogText.OffsetWhy(250, 50, 0, -150));
    }

    // Тот же путь, что у хорды отделки: направление с шумом по X и нормаль сдвига из него. Нормаль (-1, -1e-9) — левая грань.
    [Fact]
    public void FinishLineNoiseKeepsLeftFaceBase()
    {
        XYZ direction = VectorHelper.CanonicalGridDirection(new XYZ(-1e-9, 1, 0));
        XYZ normal = VectorHelper.ShiftToward(direction, new XYZ(-1, 0, 0));

        Assert.True(normal.Y < 0);
        Assert.Equal(250, DimensionThresholds.ResolveRoomOffsetMm(normal.X, normal.Y));
    }
}
