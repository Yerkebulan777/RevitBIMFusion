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
    [InlineData(2.49, 7, 5, "line-score")]
    [InlineData(5, 3.49, 5, "pair-score")]
    [InlineData(5, 7, 2.49, "merge-score")]
    [InlineData(2.5, 3.5, 2.5, null)]
    public void EachScorePassesItsOwnHalfCoefficientMinimum(double lineTotal, double pairTotal, double mergeTotal, string? rejection)
    {
        var line = new DimLineScore(lineTotal, 0, 0, 0, CrowdedCount: 1, CollisionCount: 10);
        var pair = new DimPairScore(pairTotal, 0, 0);
        var merge = new DimMergeScore { Length = mergeTotal };
        string? why = RoomLineMerger.ScoreMiss(line, pair, merge, 0);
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
