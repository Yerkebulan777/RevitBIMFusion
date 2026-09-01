using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextOutlineTests
{
    [Fact]
    public void ProxyOutlineUsesMeasuredReferenceCenterFromDragPoint()
    {
        XYZ dragPoint = new(10, 20, 0);
        XYZ referenceCenterFromCoord = new(0, -3, 0);
        var metrics = new DimensionTextGlyphMetrics(7, 4, 2, referenceCenterFromCoord);

        TextOutline outline = metrics.CreateProxyOutline(dragPoint, XYZ.BasisX);

        Assert.Equal(new XYZ(10, 17, 0), outline.Center);
        Assert.Equal(XYZ.BasisX, outline.Along);
        Assert.Equal(7, outline.Width);
        Assert.Equal(4, outline.Height);
    }

    [Fact]
    public void ProxyOutlineRotatesMeasuredReferenceCenterIntoDimensionFrame()
    {
        XYZ dragPoint = new(10, 20, 0);
        XYZ referenceCenterFromCoord = new(1, -2, 0);
        var metrics = new DimensionTextGlyphMetrics(7, 4, 2, referenceCenterFromCoord);

        TextOutline outline = metrics.CreateProxyOutline(dragPoint, XYZ.BasisY);

        Assert.Equal(new XYZ(12, 21, 0), outline.Center);
        Assert.Equal(XYZ.BasisY, outline.Along);
    }

    [Fact]
    public void ProxyOutlinePreservesMeasuredUpDirection()
    {
        XYZ dragPoint = new(10, 20, 0);
        XYZ referenceCenterFromCoord = new(0, -3, 0);
        var metrics = new DimensionTextGlyphMetrics(7, 4, 2, referenceCenterFromCoord, -1);

        TextOutline outline = metrics.CreateProxyOutline(dragPoint, XYZ.BasisX);

        Assert.Equal(new XYZ(10, 23, 0), outline.Center);
    }
}
