using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextOutlineTests
{
    [Fact]
    public void ProxyOutlineCentersGlyphOnDimensionTextPoint()
    {
        XYZ textPoint = new(10, 20, 0);
        var metrics = new TextGlyphMetrics(7, 4);

        TextOutline outline = metrics.CreateProxyOutline(textPoint, XYZ.BasisX);

        Assert.Equal(textPoint, outline.Center);
        Assert.Equal(XYZ.BasisX, outline.Along);
        Assert.Equal(7, outline.Width);
        Assert.Equal(4, outline.Height);
    }

    [Fact]
    public void RotatedOutlineSwapsExtentsSoCollisionBoxStaysAxisAligned()
    {
        var metrics = new TextGlyphMetrics(8, 2);

        Outline box = metrics.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisY).ToOutline(5);

        Assert.Equal(9, box.MinimumPoint.X, 9);
        Assert.Equal(16, box.MinimumPoint.Y, 9);
        Assert.Equal(11, box.MaximumPoint.X, 9);
        Assert.Equal(24, box.MaximumPoint.Y, 9);
    }
}
