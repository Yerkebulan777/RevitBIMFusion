using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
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
        Assert.Equal(expected, score.Total - zero.Total);
    }

    [Fact]
    public void TotalIncludesResultOnce()
    {
        var line = new DimLineScore(0, 0, 0) with { Proportion = 0.25, Mass = 0.5, DensityRows = 1 };
        double baseTotal = new DimLineScore(0, 0, 0).Total;
        Assert.Equal(baseTotal + 0.75, line.Total);
    }

    [Theory]
    [InlineData(-1.98, 1, false)]
    [InlineData(-2, 1, true)]
    [InlineData(-1, 1, false)]
    [InlineData(5, -0.01, true)]
    public void RoundedMeanMustReachZeroAfterPairPasses(double lineTotal, double pairTotal, bool rejected)
    {
        using var minimums = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        var line = new DimLineScore(lineTotal, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairTotal, 0);
        Assert.Equal(rejected, MergeScoreGate.Evaluate(line, pair) is not null);
    }

    [Theory]
    [InlineData(2.49, 7, null)]
    [InlineData(1.5, 3.5, null)]
    [InlineData(1.49, 3.5, "line-score")]
    [InlineData(5, 3.49, "pair-score")]
    [InlineData(2.5, 3.5, null)]
    public void EachScorePassesItsOwnMinimum(double lineTotal, double pairTotal, string? rejection)
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(lineTotal, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairTotal, 0);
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
    [InlineData(0, 2, 2, true, "line-score 2<3 ")]
    [InlineData(0, 3, 2, true, null)]
    [InlineData(0, 2, 2, false, null)]
    [InlineData(4, 3, 3, true, "line-score 3<4 ")]
    public void OpposingShiftRequiresRoundedMeanAtLeastThree(double lineMin, double lineTotal, double pairTotal, bool opposingShift, string? expectedPrefix)
    {
        using var minimums = new PairMinScoreScope(lineMin: lineMin, pairMin: 0);
        var line = new DimLineScore(lineTotal, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0);
        var pair = new DimPairScore(pairTotal, 0);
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
