using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(-500, 1)]
    [InlineData(0, 1)]
    [InlineData(50, 1)]
    [InlineData(100, 1)]
    [InlineData(450, 0.5)]
    [InlineData(800, 0)]
    [InlineData(1150, -0.5)]
    [InlineData(1500, -1)]
    [InlineData(2000, -1)]
    public void CollinearityUsesLongitudinalDistance(double alongGap, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(alongGap), 9);

    [Fact]
    public void CollinearityContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" + Collinearity=0.75", pair.FormatFactors());
    }
}
