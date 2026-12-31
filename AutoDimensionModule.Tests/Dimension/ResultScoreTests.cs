using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class ResultScoreTests
{
    [Theory]
    [InlineData("Proportion", 0.25)]
    [InlineData("Mass", 0.25)]
    [InlineData("DensityRows", 0)]
    public void EachResultCoefficientContributesExactlyOnceExceptLoggedRows(string factor, double expected)
    {
        var zero = new DimLineScore(0, 0, 0);
        DimLineScore score = factor switch
        {
            "Proportion" => zero with { Proportion = 0.25 },
            "Mass" => zero with { Mass = 0.25 },
            "DensityRows" => zero with { DensityRows = -1 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(expected / 9, score.Total - zero.Total, 9);
    }

    [Fact]
    public void TotalIncludesResultOnce()
    {
        var line = new DimLineScore(0, 0, 0) with { Proportion = 0.25, Mass = 0.5, DensityRows = 1 };
        double baseTotal = new DimLineScore(0, 0, 0).Total;
        Assert.Equal(baseTotal + 0.75 / 9, line.Total, 9);
    }

    [Theory]
    [InlineData(-0.99, 1, false)]
    [InlineData(-1, 0.99, true)]
    [InlineData(-1, 1, false)]
    [InlineData(1, -0.01, true)]
    public void MeanMustReachZeroWithoutRoundingAfterPairPasses(double area, double pairRooms, bool rejected)
    {
        using var minimums = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        // Keep Density neutral (0) so only the mean gate is exercised when testing negative line total.
        var line = new DimLineScore(0, area, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairRooms, 0);
        Assert.Equal(rejected, MergeScoreGate.Evaluate(line, pair) is not null);
    }

    [Fact]
    public void NegativeMeanWithoutRoundingIsRejected()
    {
        using var minimums = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        var line = new DimLineScore(0, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0) { MeanDensity = -0.3 };
        var pair = new DimPairScore(0, 0);
        // Line density is -0.1 and mean is negative (-0.017) — previously rounded to 0 and passed.
        Assert.StartsWith("line-score ", MergeScoreGate.Evaluate(line, pair, parentMinDensity: -0.5)?.Text);
    }

    [Fact]
    public void DensityGateRejectsNegativeDensityWorseThanParentsEvenWithHighPairScore()
    {
        using var minimums = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        var line = new DimLineScore(-0.9, 1, 25, CollisionCount: 0) { OwnWall = 1, Crowding = 1, Proportion = 1, Mass = 1, MeanDensity = -0.5 };
        var pair = new DimPairScore(1, 1) { Overlap = 1, Collinearity = 1, Common = 1, EndGap = 1, WallBetween = 1, Duplicates = 1, Center = 1 };
        Assert.True(line.Density < 0);
        Assert.True((line.Total + pair.Total) / 2 > 0.5);
        Assert.Contains("density<parents 0", MergeScoreGate.Evaluate(line, pair, parentMinDensity: 0)?.Text);
        // Allowed when not worse than the denser parent.
        Assert.Null(MergeScoreGate.Evaluate(line, pair, parentMinDensity: line.Density));
    }

    [Fact]
    public void DensityGateIsDisabledWhenLineMinIsNegative()
    {
        using var minimums = new PairMinScoreScope(lineMin: -1, pairMin: -1);
        var line = new DimLineScore(-1, 0, 25, CollisionCount: 0) { MeanDensity = -1 };
        var pair = new DimPairScore(0, 0);
        Assert.Null(MergeScoreGate.Evaluate(line, pair, parentMinDensity: 1));
    }

    [Theory]
    [InlineData(0.4, 0.5, null)]
    [InlineData(0.2, 0.4, null)]
    [InlineData(0.19, 0.4, "line-score")]
    [InlineData(0.5, 0.39, "pair-score")]
    [InlineData(0.3, 0.4, null)]
    public void EachScorePassesItsOwnMinimum(double lineTotal, double pairTotal, string? rejection)
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(0, lineTotal * 9, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairTotal * 9, 0);
        string? why = MergeScoreGate.Evaluate(line, pair)?.Text;
        if (rejection is null)
        {
            Assert.Null(why);
        }
        else
        {
            Assert.StartsWith(rejection + " ", why);
        }
    }

    [Theory]
    [InlineData(0, 0.09, 0.09, true, "line-score 0.09<0.1 ")]
    [InlineData(0, 0.1, 0.1, true, null)]
    [InlineData(0, 0.09, 0.09, false, null)]
    [InlineData(0.4, 0.3, 0.3, true, "line-score 0.3<0.4 ")]
    public void OpposingShiftRequiresMeanAtLeastZeroPointOne(double lineMin, double lineTotal, double pairTotal, bool opposingShift, string? expectedPrefix)
    {
        using var minimums = new PairMinScoreScope(lineMin: lineMin, pairMin: 0);
        var line = new DimLineScore(0, lineTotal * 9, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairTotal * 9, 0);
        string? why = MergeScoreGate.Evaluate(line, pair, opposingShift)?.Text;
        if (expectedPrefix is not null)
        {
            Assert.StartsWith(expectedPrefix, why);
        }
        else
        {
            Assert.Null(why);
        }
    }
}
