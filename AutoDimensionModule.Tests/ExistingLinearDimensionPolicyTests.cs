using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ExistingLinearDimensionPolicyTests
{
    [Fact]
    public void NonLinearIsIgnored()
    {
        Assert.Equal(
            ExistingLinearDimensionDisposition.Ignore,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(false, false, 0, 2, false)));
    }

    [Fact]
    public void LockedCollectsOutlines()
    {
        Assert.Equal(
            ExistingLinearDimensionDisposition.CollectOutlines,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, true, 0, 2, false)));
    }

    [Fact]
    public void GridMajorityIsKept()
    {
        Assert.Equal(
            ExistingLinearDimensionDisposition.Keep,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, false, 1, 1, false)));
        Assert.Equal(
            ExistingLinearDimensionDisposition.Keep,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, false, 2, 0, false)));
    }

    [Fact]
    public void UngroupedWallsAreDeleted()
    {
        Assert.Equal(
            ExistingLinearDimensionDisposition.Delete,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, false, 1, 2, false)));
        Assert.Equal(
            ExistingLinearDimensionDisposition.Delete,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, false, 0, 2, false)));
    }

    [Fact]
    public void GroupedWallsAreKept()
    {
        Assert.Equal(
            ExistingLinearDimensionDisposition.Keep,
            ExistingLinearDimensionPolicy.Decide(new ExistingLinearDimensionFacts(true, false, 0, 2, true)));
    }
}
