using GeometryUtils;
using Xunit;

namespace OtherModules.Tests;

public class PlanarMathTests
{
    [Theory]
    [InlineData(0, 10, 5, 20, 5)]
    [InlineData(0, 10, 10, 20, 0)]
    [InlineData(0, 10, 15, 20, -5)]
    [InlineData(0, 10, 2, 3, 1)]
    public void OverlapIsSignedCommonLength(double aMin, double aMax, double bMin, double bMax, double expected)
        => Assert.Equal(expected, PlanarMath.Overlap(aMin, aMax, bMin, bMax));

    [Fact]
    public void PointInsideSquareIsInsidePolygon()
    {
        IReadOnlyList<XYZ> square =
        [
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            new XYZ(10, 10, 0),
            new XYZ(0, 10, 0),
        ];

        Assert.True(PlanarMath.IsPointInsidePolygon(new XYZ(5, 5, 0), square));
        Assert.False(PlanarMath.IsPointInsidePolygon(new XYZ(15, 5, 0), square));
    }

    [Fact]
    public void HoleXorPutsInteriorOfHoleOutside()
    {
        IReadOnlyList<IReadOnlyList<XYZ>> loops =
        [
            [
                new XYZ(0, 0, 0),
                new XYZ(10, 0, 0),
                new XYZ(10, 10, 0),
                new XYZ(0, 10, 0),
            ],
            [
                new XYZ(4, 4, 0),
                new XYZ(6, 4, 0),
                new XYZ(6, 6, 0),
                new XYZ(4, 6, 0),
            ],
        ];

        Assert.True(PlanarMath.IsPointInsidePolygon(new XYZ(1, 1, 0), loops));
        Assert.False(PlanarMath.IsPointInsidePolygon(new XYZ(5, 5, 0), loops));
    }

    [Fact]
    public void CentroidOfLIsAreaCenter()
    {
        IReadOnlyList<XYZ> shape =
        [
            new XYZ(0, 0, 4),
            new XYZ(4, 0, 4),
            new XYZ(4, 1, 4),
            new XYZ(1, 1, 4),
            new XYZ(1, 3, 4),
            new XYZ(0, 3, 4),
        ];

        XYZ center = PlanarMath.Centroid(shape);

        Assert.Equal(1.5, center.X, 6);
        Assert.Equal(1, center.Y, 6);
        Assert.Equal(4, center.Z, 6);
    }
}
