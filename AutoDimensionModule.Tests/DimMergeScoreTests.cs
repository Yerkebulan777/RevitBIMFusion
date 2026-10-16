using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class DimMergeScoreTests
{
    [Theory]
    [InlineData("Proportion", 0.25)]
    [InlineData("Unique", -0.25)]
    [InlineData("Length", 0.25)]
    [InlineData("TextMargin", -0.25)]
    [InlineData("OwnWall", -0.25)]
    [InlineData("DensityRows", 0)]
    public void EachResultCoefficientContributesExactlyOnceExceptLoggedRows(string factor, double expected)
    {
        var zero = new DimMergeScore();
        DimMergeScore score = factor switch
        {
            "Proportion" => zero with { Proportion = 0.25 },
            "Unique" => zero with { Unique = -0.25 },
            "Length" => zero with { Length = 0.25 },
            "TextMargin" => zero with { TextMargin = -0.25 },
            "OwnWall" => zero with { OwnWall = -0.25 },
            "DensityRows" => zero with { DensityRows = -1 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(expected, score.Total);
    }

    [Theory]
    [InlineData(-0.25, 0, "pair-score")]
    [InlineData(0, 10, null)]
    [InlineData(0, 10.01, "score")]
    [InlineData(0.25, 10.25, null)]
    [InlineData(0.25, 10.26, "score")]
    public void TextMarginCountsInBothExistingMergeThresholds(double margin, double minimum, string? rejection)
    {
        var line = new DimLineScore(1, 1, 1, double.PositiveInfinity);
        var pair = new DimPairScore(1, 1, 1);
        var merge = new DimMergeScore { Length = 1, Proportion = 1, TextMargin = margin, DensityRows = -1 };

        string? why = RoomLineMerger.ScoreMiss(line, pair, merge, minimum);

        if (rejection is null)
        {
            Assert.Null(why);
        }
        else
        {
            Assert.StartsWith(rejection + " ", why);
            Assert.Contains("TextMargin", why);
        }
    }
}
