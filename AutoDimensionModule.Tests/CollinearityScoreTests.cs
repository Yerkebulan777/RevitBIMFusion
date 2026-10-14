using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(0, 1000, 1)]
    [InlineData(250, 1000, 0.75)]
    [InlineData(500, 1000, 0.5)]
    [InlineData(1000, 1000, 0)]
    [InlineData(1500, 1000, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(1, 0, 0)]
    public void BonusFallsWithDistanceRelativeToCommonLimit(double gap, double limit, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(gap, limit));

    [Fact]
    public void BonusContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0, 0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" v0.75", pair.Factors());
    }
}
