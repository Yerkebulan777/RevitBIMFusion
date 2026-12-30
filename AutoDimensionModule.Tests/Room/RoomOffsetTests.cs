using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Settings;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomOffsetTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 500, 0)]
    [InlineData((int)BoundaryWeight.Insulation, 501, 300)]
    [InlineData((int)BoundaryWeight.Insulation, 2999, 300)]
    [InlineData((int)BoundaryWeight.Insulation, 3000, 0)]
    [InlineData((int)BoundaryWeight.RoomHole, 2000, 300)]
    [InlineData((int)BoundaryWeight.Brickwork, 2000, 300)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1499, 300)]
    [InlineData((int)BoundaryWeight.Auxiliary, 1500, 0)]
    [InlineData((int)BoundaryWeight.Invisible, 2000, 0)]
    public void ExtraShiftOnlyForEligibleWeightsAndLengths(int weightValue, double lengthMm, double expectedMm)
    {
        var weight = (BoundaryWeight)weightValue;
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetExtraMm(weight, lengthMm, isoperimetricAreaM2: 10, wallAxisGapMm: 3000));
    }

    [Theory]
    [InlineData(5, 6000, 0)]
    [InlineData(5.1, 1499, 0)]
    [InlineData(5.1, 1500, 150)]
    [InlineData(10, 1540, 150)]
    [InlineData(10, 1750, 200)]
    [InlineData(10, 5000, 500)]
    [InlineData(20, int.MaxValue, 0)]
    public void ExtraShiftIsTenPercentOfGapCappedAndRoundedTo50(double areaM2, int wallGapMm, double expectedMm)
    {
        Assert.Equal(expectedMm, DimensionThresholds.ResolveRoomOffsetExtraMm(BoundaryWeight.Insulation, lengthMm: 2000, areaM2, wallGapMm));
    }

    [Fact]
    public void ExtraShiftSnapIsAwayFromZero()
    {
        // Binary-exact midpoint pins the mode: 325 → 6.5 steps → 350 away-from-zero, 300 banker's.
        Assert.Equal(350, DimensionThresholds.SnapExtraMm(325));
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

    [Fact]
    public void OffsetReasonNamesBaseAndNonZeroCorrections()
    {
        Assert.Equal("(base250)", DimLineLogText.FormatOffsetReason(250, 0, 0));
        Assert.Equal("(base500+gap150)", DimLineLogText.FormatOffsetReason(500, 150, 0));
        Assert.Equal("(base250+gap50-short150)", DimLineLogText.FormatOffsetReason(250, 50, -150));
    }

    [Fact]
    public void FinishLineNoiseKeepsLeftFaceBase()
    {
        XYZ direction = VectorHelper.CanonicalGridDirection(new XYZ(-1e-9, 1, 0));
        XYZ normal = VectorHelper.ShiftToward(direction, new XYZ(-1, 0, 0));

        Assert.True(normal.Y < 0);
        Assert.Equal(250, DimensionThresholds.ResolveRoomOffsetMm(normal.X, normal.Y));
    }
}
