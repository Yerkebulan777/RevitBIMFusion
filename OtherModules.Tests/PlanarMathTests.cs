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

    [Fact]
    public void SegmentIntersectsPolygonInteriorHandlesInsideCrossingOutsideAndBoundary()
    {
        IReadOnlyList<XYZ> square =
        [
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            new XYZ(10, 10, 0),
            new XYZ(0, 10, 0),
        ];

        // Completely inside
        Assert.True(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(2, 5, 0), new XYZ(8, 5, 0), [square]));
        // Crossing through polygon with both endpoints and overall midpoint outside
        Assert.True(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(-5, 5, 0), new XYZ(35, 5, 0), [square]));
        // Completely outside
        Assert.False(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(-5, 15, 0), new XYZ(15, 15, 0), [square]));
        // Lying collinearly on boundary edge
        Assert.False(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(0, 0, 0), new XYZ(10, 0, 0), [square]));
        // Grazing a corner vertex from outside
        Assert.False(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(-5, 5, 0), new XYZ(5, -5, 0), [square]));
    }

    [Fact]
    public void SegmentIntersectsPolygonInteriorHandlesConcaveShapeAndHoles()
    {
        IReadOnlyList<XYZ> uShape =
        [
            new XYZ(0, 0, 0),
            new XYZ(10, 0, 0),
            new XYZ(10, 10, 0),
            new XYZ(8, 10, 0),
            new XYZ(8, 2, 0),
            new XYZ(2, 2, 0),
            new XYZ(2, 10, 0),
            new XYZ(0, 10, 0),
        ];

        // Stays inside the empty notch between legs -> false.
        Assert.False(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(3, 6, 0), new XYZ(7, 6, 0), [uShape]));
        // Crosses through the legs and notch -> true.
        Assert.True(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(-1, 6, 0), new XYZ(11, 6, 0), [uShape]));

        IReadOnlyList<IReadOnlyList<XYZ>> withHole =
        [
            [
                new XYZ(0, 0, 0),
                new XYZ(10, 0, 0),
                new XYZ(10, 10, 0),
                new XYZ(0, 10, 0),
            ],
            [
                new XYZ(3, 3, 0),
                new XYZ(7, 3, 0),
                new XYZ(7, 7, 0),
                new XYZ(3, 7, 0),
            ],
        ];

        // Strictly inside the hole
        Assert.False(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(4, 5, 0), new XYZ(6, 5, 0), withHole));
        // Crosses the ring around the hole
        Assert.True(PlanarMath.SegmentIntersectsPolygonInterior(new XYZ(1, 5, 0), new XYZ(9, 5, 0), withHole));
    }
}
