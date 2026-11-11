using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimLineMinimumLengthTests
{
    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, true)]
    [InlineData((int)BoundaryWeight.Insulation, false)]
    [InlineData((int)BoundaryWeight.RoomHole, true)]
    [InlineData((int)BoundaryWeight.RoomHole, false)]
    [InlineData((int)BoundaryWeight.Brickwork, true)]
    [InlineData((int)BoundaryWeight.Brickwork, false)]
    [InlineData((int)BoundaryWeight.Auxiliary, true)]
    [InlineData((int)BoundaryWeight.Auxiliary, false)]
    public void MinimumUsesWholeMillimetersAndIncludesExactThreshold(int weight, bool cardinal)
    {
        var boundaryWeight = (BoundaryWeight)weight;
        double minimumMm = boundaryWeight.GetMinLengthMm();
        Assert.Equal(minimumMm, boundaryWeight.GetMinLengthMm(cardinal));
        XYZ direction = cardinal ? XYZ.BasisX : new XYZ(1, 1, 0).Normalize();
        XYZ normal = XYZ.BasisZ.CrossProduct(direction);
        var line = new DimLine(direction, normal, 0, 0, 0, []) { Weight = boundaryWeight };

        foreach (double differenceMm in new[] { -0.6, -0.4, 0, 0.4 })
        {
            double length = UnitManager.MmToFoot(minimumMm + differenceMm);
            DimLine measured = line with { AlongMax = length };
            bool expected = differenceMm >= -0.4;

            Assert.Equal(expected, measured.MeetsMinimumLength);
            Assert.Equal(expected, RoomBoundaryFilter.DropShort([measured]).Count == 1);
        }
    }

    [Fact]
    public void InvisibleLineNeverMeetsMinimumLength()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 100, 0, []) { Weight = BoundaryWeight.Invisible };

        Assert.False(line.MeetsMinimumLength);
        Assert.Empty(RoomBoundaryFilter.DropShort([line]));
    }
}
