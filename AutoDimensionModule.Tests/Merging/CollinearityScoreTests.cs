using System.Globalization;
using System.Text.RegularExpressions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CollinearityScoreTests
{
    [Theory]
    [InlineData(-505, 0)]
    [InlineData(-10, 1)]
    [InlineData(0, 1)]
    [InlineData(5, 1)]
    [InlineData(10, 1)]
    [InlineData(257.5, 0.5)]
    [InlineData(505, 0)]
    [InlineData(752.5, -0.5)]
    [InlineData(1000, -1)]
    [InlineData(1500, -1)]
    public void CollinearityUsesTransverseDistance(double perpGap, double expected)
        => Assert.Equal(expected, DimPairScore.CollinearityShare(perpGap), 9);

    [Fact]
    public void CollinearityContributesToTotalAndJournal()
    {
        var pair = new DimPairScore(0, 0) { Collinearity = 0.75 };
        Assert.Equal(0.75 / 9, pair.Total, 9);
        Assert.Contains(" + Collinearity=0.75", pair.FormatFactors());
    }

    [Theory]
    [InlineData(10, 0, false, 1)]
    [InlineData(10, 500, false, 1)]
    [InlineData(10, 500, true, 1)]
    [InlineData(505, 0, false, 0)]
    [InlineData(505, 500, false, 0)]
    [InlineData(-505, 0, false, 0)]
    [InlineData(505, 0, true, 0)]
    [InlineData(1000, -500, false, -1)]
    [InlineData(1000, 0, true, -1)]
    [InlineData(1500, 0, false, -1)]
    public void MergeCollinearityDependsOnlyOnTransverseGapNotAlongGap(double secondY, double alongShiftMm, bool opposing, double expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLineJournal.Lines.Clear();
        DimLine first = Line(1, 0, length: 900);
        DimLine second = Line(2, opposing ? -secondY : secondY, sign: opposing ? -1 : 1, length: 900) with
        {
            AlongMin = Mm(900 + alongShiftMm),
            AlongMax = Mm(1800 + alongShiftMm),
        };

        Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter())));
        Assert.Equal(expected, MergePairFactors.Of(first, second).Collinearity, 2);
    }

    [Fact]
    public void MergeRejectionInputsLogTransverseGapWithoutAlongGap()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: 0.95);
        DimLineJournal.Lines.Clear();
        DimLine first = Line(1, 0, length: 900);
        DimLine second = Line(2, 825, length: 900) with
        {
            AlongMin = Mm(1400),
            AlongMax = Mm(2300),
        };

        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter())).Count);
        Assert.Contains(DimLineJournal.Lines, text =>
            text.Contains("pair-score") && text.Contains("perp=825 ") && !text.Contains("along gap"));
    }
}
