using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LinkCleanupPolicyTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ShouldDeleteReturnsTrueOnlyForUnloadedLinks(bool isLoaded, bool expected)
    {
        Assert.Equal(expected, LinkCleanupPolicy.ShouldDelete(isLoaded));
    }
}
