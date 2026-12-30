using AutoDimensionModule.Pipeline;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionReferencePairsTests
{
    [Fact]
    public void ChainInsideOneExistingDimensionIsCoveredRegardlessOfOrder()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b", "c"]);
        Assert.True(existing.Covers(["b", "a"]));
        Assert.True(existing.Covers(["c", "a", "b"]));
    }

    [Fact]
    public void ChainWithAnUnmeasuredReferenceIsNotCovered()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b"]);
        Assert.False(existing.Covers(["a", "b", "x"]));
        Assert.False(existing.Covers(["a", "x"]));
        Assert.False(existing.Covers(["a"]));
        Assert.False(existing.Covers([]));
    }

    [Fact]
    public void SeparateDimensionsDoNotCoverTheGapBetweenThem()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b"]);
        existing.Add(["c", "d"]);
        Assert.False(existing.Covers(["a", "b", "c", "d"]));
        Assert.False(existing.Covers(["a", "c"]));
    }

    [Fact]
    public void DimensionsSharingAReferenceTogetherCoverTheChain()
    {
        var existing = new DimensionReferencePairs();
        existing.Add(["a", "b"]);
        existing.Add(["b", "c"]);
        Assert.True(existing.Covers(["a", "b", "c"]));
    }
}
