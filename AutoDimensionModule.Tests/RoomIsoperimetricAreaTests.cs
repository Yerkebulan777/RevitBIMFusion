using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RoomIsoperimetricAreaTests
{
    [Fact]
    public void SizeUsesFiveAndTenSquareMetresAsInclusiveLowerBounds()
    {
        Assert.Equal(RoomSize.Small, RoomIsoperimetricArea.Classify(4.999));
        Assert.Equal(RoomSize.Medium, RoomIsoperimetricArea.Classify(5));
        Assert.Equal(RoomSize.Medium, RoomIsoperimetricArea.Classify(9.999));
        Assert.Equal(RoomSize.Large, RoomIsoperimetricArea.Classify(10));
    }

    [Fact]
    public void OffCentreOpeningShiftsTheCentreOfTheRoomFootprint()
    {
        XYZ[] opening = [new(7, 1, 0), new(11, 1, 0), new(11, 5, 0), new(7, 5, 0)];

        XYZ center = RoomOutline.CentroidWithHoles(new XYZ(6, 3, 0), 72, [(opening, 16)]);

        Assert.Equal(36d / 7d, center.X, 9);
        Assert.Equal(3d, center.Y, 9);
    }

    [Fact]
    public void CompactSquareEqualsAreaTimesPiOverFour()
    {
        Assert.Equal(25.0 * Math.PI, RoomIsoperimetricArea.Calculate(100.0, 40.0));
    }

    [Fact]
    public void SameGeometricAreaCorridorLosesToCompactSquare()
    {
        double square = RoomIsoperimetricArea.Calculate(100.0, 40.0);
        double corridor = RoomIsoperimetricArea.Calculate(100.0, 104.0);
        Assert.True(square > corridor);
    }

    [Fact]
    public void ZeroOrNegativePerimeterYieldsZero()
    {
        Assert.Equal(0.0, RoomIsoperimetricArea.Calculate(100.0, 0.0));
        Assert.Equal(0.0, RoomIsoperimetricArea.Calculate(100.0, -1.0));
    }
}
