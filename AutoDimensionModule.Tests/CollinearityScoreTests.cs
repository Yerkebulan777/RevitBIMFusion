using System.Globalization;
using System.Text.RegularExpressions;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(-825, 0)]
    [InlineData(-150, 1)]
    [InlineData(0, 1)]
    [InlineData(100, 1)]
    [InlineData(150, 1)]
    [InlineData(487.5, 0.5)]
    [InlineData(825, 0)]
    [InlineData(1162.5, -0.5)]
    [InlineData(1500, -1)]
    [InlineData(2000, -1)]
    public void CollinearityUsesTransverseDistance(double perpGap, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(perpGap), 9);

    [Fact]
    public void CollinearityContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75, pair.Total);
        Assert.Contains(" + Collinearity=0.75", pair.FormatFactors());
    }

    [Theory]
    [InlineData(150, 0, false, 1)]
    [InlineData(150, 500, false, 1)]
    [InlineData(150, 500, true, 1)]
    [InlineData(825, 0, false, 0)]
    [InlineData(825, 500, false, 0)]
    [InlineData(825, 0, true, 0)]
    [InlineData(1500, -500, false, -1)]
    public void MergeCollinearityDependsOnlyOnTransverseGapNotAlongGap(double perpGapMm, double alongShiftMm, bool opposing, double expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLineJournal.Lines.Clear();
        DimLine first = Line(1, 0, length: 900);
        DimLine second = Line(2, perpGapMm, sign: opposing ? -1 : 1, length: 900) with
        {
            AlongMin = Mm(900 + alongShiftMm),
            AlongMax = Mm(1800 + alongShiftMm),
            PerpOffset = Mm(opposing ? -perpGapMm : perpGapMm),
        };

        Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter())));
        Assert.True(LogsCollinearity(expected), string.Join("\n", DimLineJournal.Lines));
    }

    private static bool LogsCollinearity(double expected) => DimLineJournal.Lines.Any(text =>
        Regex.Match(text, @" \+ Collinearity=(-?\d+(?:[.,]\d+)?) \+ ") is { Success: true } match
        && Math.Abs(double.Parse(match.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) - expected) < 0.005);
}
