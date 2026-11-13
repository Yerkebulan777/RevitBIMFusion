using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCopyTextPositionTests
{
    [Theory]
    [InlineData(-151, false)]
    [InlineData(-150, true)]
    [InlineData(-75, true)]
    [InlineData(0, true)]
    [InlineData(75, true)]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void CenteredSourceTextKeepsDefaultPosition(double alongMm, bool expected)
    {
        var offset = new XYZ(UnitManager.MmToFoot(alongMm), UnitManager.MmToFoot(100), 0);
        double tolerance = DimensionCopyTolerances.Default.PositionFt;

        Assert.Equal(expected, DimensionCopyGeometry.KeepDefaultTextPosition(offset, new XYZ(1, 0, 0), tolerance));
    }

    [Theory]
    [InlineData(-151, false)]
    [InlineData(-150, true)]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void VerticalReversedDimensionUsesItsOwnDirection(double alongMm, bool expected)
    {
        var offset = new XYZ(UnitManager.MmToFoot(100), UnitManager.MmToFoot(alongMm), 0);
        double tolerance = DimensionCopyTolerances.Default.PositionFt;

        Assert.Equal(expected, DimensionCopyGeometry.KeepDefaultTextPosition(offset, new XYZ(0, -1, 0), tolerance));
    }

    [Fact]
    public void UnreadableSourcePositionIsNotClassifiedAsCentered()
    {
        double tolerance = DimensionCopyTolerances.Default.PositionFt;

        Assert.False(DimensionCopyGeometry.KeepDefaultTextPosition(null, new XYZ(1, 0, 0), tolerance));
    }

    [Theory]
    [InlineData(44, 0)]
    [InlineData(45, 0)]
    [InlineData(46, -1)]
    public void FaceMatchingUsesFortyFiveMillimetreTolerance(double shiftMm, int expected)
    {
        var source = new CopyWitness(1, false, 0, 0, 1);
        var face = new CopyFacePlan(2, UnitManager.MmToFoot(shiftMm), -1, 1);

        Assert.Equal(expected, DimensionCopyGeometry.SelectFace(source, [face], DimensionCopyTolerances.Default));
    }

    [Theory]
    [InlineData(149, true)]
    [InlineData(151, false)]
    public void SegmentLengthUsesOneHundredFiftyMillimetreTolerance(double differenceMm, bool expected)
    {
        double source = UnitManager.MmToFoot(1000);
        double target = UnitManager.MmToFoot(1000 + differenceMm);

        DimensionCopyStatus status = DimensionCopyGeometry.ValidateMeasurements([source], [target], null, DimensionCopyTolerances.Default, out _);
        Assert.Equal(expected, status == DimensionCopyStatus.Ready);
    }
}