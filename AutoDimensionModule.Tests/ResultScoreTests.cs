using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class ResultScoreTests
{
    [Theory]
    [InlineData("Proportion", 0.25)]
    [InlineData("Length", 0.25)]
    [InlineData("TextMargin", -0.25)]
    [InlineData("DensityRows", 0)]
    public void EachResultCoefficientContributesExactlyOnceExceptLoggedRows(string factor, double expected)
    {
        var zero = new DimLineScore(0, 0, 0, 0);
        DimLineScore score = factor switch
        {
            "Proportion" => zero with { Proportion = 0.25 },
            "Length" => zero with { Length = 0.25 },
            "TextMargin" => zero with { TextMargin = -0.25 },
            "DensityRows" => zero with { DensityRows = -1 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(expected, score.Total - zero.Total);
    }

    [Fact]
    public void TotalIncludesResultOnce()
    {
        var line = new DimLineScore(0, 0, 0, 0) with { Proportion = 0.25, Length = 0.5, TextMargin = -0.25, DensityRows = 1 };
        double baseTotal = new DimLineScore(0, 0, 0, 0).Total;
        Assert.Equal(baseTotal + 0.5, line.Total);
    }

    [Theory]
    [InlineData(2.49, 7, "line-score")]
    [InlineData(5, 3.49, "pair-score")]
    [InlineData(2.5, 3.5, null)]
    public void EachScorePassesItsOwnMinimum(double lineTotal, double pairTotal, string? rejection)
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(lineTotal, 0, 0, 0, CollisionCount: 5);
        var pair = new DimPairScore(pairTotal, 0, 0);
        string? why = RoomLineMerger.GetScoreRejectionReason(line, pair);
        if (rejection is null)
        {
            Assert.Null(why);
        }
        else
        {
            Assert.StartsWith(rejection + " ", why);
        }
    }
}
