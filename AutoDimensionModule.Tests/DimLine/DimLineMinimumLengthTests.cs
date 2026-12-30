using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class DimLineMinimumLengthTests
{
    [Fact]
    public void DroppedLinesAreNamedInTheRoomsJournal()
    {
        var kept = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 0, 0, []) { Weight = BoundaryWeight.Brickwork, AlongMax = 100, TraceId = 1 };
        DimLine shorter = kept with { AlongMax = UnitManager.MmToFoot(1), TraceId = 2 };
        DimLine invisible = kept with { Weight = BoundaryWeight.Invisible, TraceId = 3 };
        DimLineJournal.Lines.Clear();

        _ = RoomBoundaryFilter.DropShort([kept, shorter, invisible]);

        Assert.Collection(DimLineJournal.Lines,
            static row => Assert.StartsWith("04 DIM Rooms dropped #2 Brickwork 1 mm", row),
            static row => Assert.StartsWith("04 DIM Rooms dropped #3 Invisible", row));
    }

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
