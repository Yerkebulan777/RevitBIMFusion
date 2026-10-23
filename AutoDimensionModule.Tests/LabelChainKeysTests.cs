using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelChainKeysTests
{
    [Fact]
    public void SourceUniqueIdDistinguishesIdenticalGeometry()
    {
        LabelPoint along = new(1, 0);
        LabelPoint[] centers = [new(0, 0), new(4, 0)];
        string first = LabelChainKeys.BuildFromSource("dim-a", along, centers);
        string second = LabelChainKeys.BuildFromSource("dim-b", along, centers);
        Assert.NotEqual(first, second);
        Assert.StartsWith("dim-a:", first);
        Assert.StartsWith("dim-b:", second);
    }

    [Fact]
    public void CenterOrderDoesNotChangeKey()
    {
        LabelPoint along = new(1, 0);
        LabelPoint[] forward = [new(0, 0), new(2, 0), new(4, 0)];
        LabelPoint[] reverse = [new(4, 0), new(0, 0), new(2, 0)];
        Assert.Equal(LabelChainKeys.BuildFromSource("dim", along, forward), LabelChainKeys.BuildFromSource("dim", along, reverse));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ReversedChainOrdersSegmentsByCanonicalAlong(double alongX, double alongY)
    {
        var along = new LabelPoint(alongX, alongY);
        LabelPoint[] reversed =
        [
            along * 1.4,
            along * 0.7,
            along * 0
        ];
        Assert.Equal([2, 1, 0], LabelChainKeys.OrderByAlong(reversed, along));
    }
}
