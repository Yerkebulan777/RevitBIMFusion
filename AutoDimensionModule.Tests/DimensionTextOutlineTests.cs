using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionTextOutlineTests
{
    [Fact]
    public void RotatedOutlineSwapsExtentsOfItsBounds()
    {
        var metrics = new LabelMetrics(2, 8);

        var box = metrics.CreateProxyOutline(new XYZ(10, 20, 0), XYZ.BasisY).ToQuad().Bounds;

        Assert.Equal(8, box.MinX, 9);
        Assert.Equal(16, box.MinY, 9);
        Assert.Equal(10, box.MaxX, 9);
        Assert.Equal(24, box.MaxY, 9);
    }
}
