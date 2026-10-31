using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionReferencePairsTests
{
    [Fact]
    public void SharedReferencesAreDetectedRegardlessOfOrderAndChainLength()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b", "c"]);
        Assert.True(existing.Overlaps(["b", "a"]));
        Assert.True(existing.Overlaps(["c", "x", "a"]));
        Assert.False(existing.Overlaps(["a", "x"]));
        Assert.False(existing.Overlaps(["a"]));
    }

    [Fact]
    public void ReferencesFromDifferentDimensionsDoNotFormAPair()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b"]);
        existing.Add(["c", "d"]);
        Assert.False(existing.Overlaps(["a", "c"]));
        Assert.True(existing.Overlaps(["d", "c"]));
    }
}
