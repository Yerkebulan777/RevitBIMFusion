using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(50, 0, 5.0 / 6)]
    [InlineData(75, 0, 0.75)]
    [InlineData(-75, 0, 0.75)]
    [InlineData(150, 0, 0.5)]
    [InlineData(300, 0, 0)]
    [InlineData(301, 0, 0)]
    [InlineData(0, 300, 1)]
    [InlineData(75, 300, 0.75)]
    [InlineData(0, 301, 0)]
    [InlineData(75, 301, 0)]
    [InlineData(0, -225, 1)]
    [InlineData(75, -4000, 0.75)]
    public void BonusUsesTransverseDistanceAndLongitudinalGate(double perpGap, double alongGap, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(perpGap, alongGap), 9);

    [Fact]
    public void BonusContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" Collinearity0.75", pair.Factors());
    }
}
