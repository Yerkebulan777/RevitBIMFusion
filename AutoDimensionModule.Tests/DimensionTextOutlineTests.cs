using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextOutlineTests
{
    [Fact]
    public void ProxyOutlineMirrorsMeasuredCenterAcrossDimensionDragPoint()
    {
        XYZ dragPoint = new(10, 20, 0);
        XYZ referenceCenterFromCoord = new(0, -3, 0);
        var metrics = new DimensionTextGlyphMetrics(7, 4, 2, referenceCenterFromCoord);

        TextOutline outline = metrics.CreateProxyOutline(dragPoint, XYZ.BasisX);

        Assert.Equal(new XYZ(10, 23, 0), outline.Center);
        Assert.Equal(XYZ.BasisX, outline.Along);
        Assert.Equal(7, outline.Width);
        Assert.Equal(4, outline.Height);
    }

    [Fact]
    public void ProxyOutlineRotatesMirroredCenterIntoDimensionFrame()
    {
        XYZ dragPoint = new(10, 20, 0);
        XYZ referenceCenterFromCoord = new(1, -2, 0);
        var metrics = new DimensionTextGlyphMetrics(7, 4, 2, referenceCenterFromCoord);

        TextOutline outline = metrics.CreateProxyOutline(dragPoint, XYZ.BasisY);

        Assert.Equal(new XYZ(8, 21, 0), outline.Center);
        Assert.Equal(XYZ.BasisY, outline.Along);
    }

}
