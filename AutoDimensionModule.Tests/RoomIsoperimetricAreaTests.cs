using AutoDimensionModule.Models;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RoomIsoperimetricAreaTests
{
    [Fact]
    public void CompactSquareEqualsAreaTimesPiOverFour()
    {
        // 10×10: S=100, P=40 → 4πS/P² = π/4; изопериметрическая площадь = 25π
        Assert.Equal(25.0 * Math.PI, RoomIsoperimetricArea.From(100.0, 40.0));
    }

    [Fact]
    public void SameGeometricAreaCorridorLosesToCompactSquare()
    {
        double square = RoomIsoperimetricArea.From(100.0, 40.0);
        double corridor = RoomIsoperimetricArea.From(100.0, 104.0); // 50×2
        Assert.True(square > corridor);
    }

    [Fact]
    public void ZeroOrNegativePerimeterYieldsZero()
    {
        Assert.Equal(0.0, RoomIsoperimetricArea.From(100.0, 0.0));
        Assert.Equal(0.0, RoomIsoperimetricArea.From(100.0, -1.0));
    }
}
