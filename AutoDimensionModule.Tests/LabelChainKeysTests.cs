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
        string first = LabelChainKeys.FromSource("dim-a", along, centers);
        string second = LabelChainKeys.FromSource("dim-b", along, centers);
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
        Assert.Equal(LabelChainKeys.FromSource("dim", along, forward), LabelChainKeys.FromSource("dim", along, reverse));
    }
}
