using AutoDimensionModule.Perimeter;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanOutlineTests
{
    [Theory]
    [InlineData(10, 20, 14, 20, 1, 2, 9, 18, 15, 22)]
    [InlineData(10, 20, 10, 24, 1, 2, 8, 19, 12, 25)]
    [InlineData(10, 20, 13, 24, 1, 2, 7.8, 18, 15.2, 26)]
    [InlineData(13, 24, 10, 20, 1, 2, 7.8, 18, 15.2, 26)]
    [InlineData(10, 20, 10, 20, 1, 2, 9, 18, 11, 22)]
    [InlineData(10, 20, 14, 20, -3, -2, 11, 18, 13, 22)]
    [InlineData(0, 0, 0, 0, 0, 0, -1e-7, -1e-7, 1e-7, 1e-7)]
    public void FromLineKeepsPaddedBoundsAndCutElevation(
        double x0, double y0, double x1, double y1, double alongMargin, double perpendicularMargin,
        double minX, double minY, double maxX, double maxY)
    {
        var outline = PlanOutline.CreateAroundLine(new XYZ(x0, y0, -100), new XYZ(x1, y1, 100), alongMargin, perpendicularMargin, 7);

        Assert.Equal(minX, outline.MinimumPoint.X, 9);
        Assert.Equal(minY, outline.MinimumPoint.Y, 9);
        Assert.Equal(maxX, outline.MaximumPoint.X, 9);
        Assert.Equal(maxY, outline.MaximumPoint.Y, 9);
        Assert.Equal(2, outline.MinimumPoint.Z);
        Assert.Equal(12, outline.MaximumPoint.Z);
    }
}
