using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(50, 0, 1)]
    [InlineData(275, 0, 0.5)]
    [InlineData(-275, 0, 0.5)]
    [InlineData(100, 0, 8.0 / 9)]
    [InlineData(500, 0, 0)]
    [InlineData(501, 0, 0)]
    [InlineData(0, 300, 1)]
    [InlineData(275, 300, 0.5)]
    [InlineData(0, 301, 0)]
    [InlineData(275, 301, 0)]
    [InlineData(0, -225, 1)]
    [InlineData(275, -4000, 0.5)]
    public void BonusUsesTransverseDistanceAndLongitudinalGate(double perpGap, double alongGap, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(perpGap, alongGap), 9);

    [Fact]
    public void BonusContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" + Collinearity=0.75", pair.FormatFactors());
    }
}
