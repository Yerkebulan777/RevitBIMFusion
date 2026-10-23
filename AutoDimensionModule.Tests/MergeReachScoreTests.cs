using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeReachScoreTests
{
    [Theory]
    [InlineData(0, "0", "0")]
    [InlineData(1, "1", "0.2")]
    [InlineData(2, "2", "0.4")]
    [InlineData(3, "3", "0.6")]
    [InlineData(4, "4", "0.8")]
    [InlineData(5, "5+", "1")]
    [InlineData(6, "5+", "1")]
    public void ReachCountsDistinctOtherPartnersAndSaturates(int continuations, string reach, string share)
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(Enumerable.Range(1, continuations + 2).Select(id => Line(id, 0)).ToArray(),
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, 1) }));
        Assert.Single(result);
        string first = DimLineJournal.Lines.First(text => text.Contains("→"));
        Assert.Contains("#1+#2", first);
        Assert.Contains(" reach " + reach + " score ", first);
        Assert.Contains("ReachShare=" + share, first);
    }

    [Theory]
    [InlineData(0.1, 3)]
    [InlineData(1.1, 2)]
    public void LimitedReachBonusCompetesWithBaseScore(double difference, int winner)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Math.Abs(Math.Abs(line.PerpOffset) - Mm(2000)) < 1e-8
                ? line.PerpOffset > 0 ? 1 : 1 - difference
                : -1),
        };
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 10000), Line(2, 2000, length: 10000),
            Line(3, -2000, length: 10000), Line(4, -2000, length: 10000)], Context(references));
        Assert.Contains("#1+#" + winner, DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void ReachCanChangeTheWinningPosition()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, line.OwnBoundaryElementIds.Count > 2 ? -1
                : line.OwnBoundaryElementIds.Any(id => id.Value == 2)
                ? line.PerpOffset >= Mm(999) ? 1 : line.PerpOffset >= Mm(499) ? 0.95 : 0.9
                : -0.5),
        };
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 10000), Line(2, 1000, length: 10000),
            Line(3, -2000, length: 10000), Line(4, -2000, length: 10000)], Context(references));
        string first = DimLineJournal.Lines.First(text => text.Contains("→"));
        Assert.Contains("#1+#2", first);
        Assert.Contains("reach 2", first);
        Assert.Equal(500, RevitUtils.Helpers.UnitManager.FootToWholeMm(result.Single(line => line.OwnBoundaryElementIds.Any(id => id.Value == 1)).PerpOffset));
        Assert.Contains("ReachShare=0.4", first);
    }

    [Fact]
    public void ReachCannotAdmitAPairBelowItsMinimum()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, line.OwnBoundaryElementIds.Any(id => id.Value == 2) ? -1 : 1),
        };
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 100), Line(3, 100), Line(4, 100)], Context(references));
        Assert.DoesNotContain("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
    }
    [Fact]
    public void SaturatedReachDoesNotPreferSixContinuationsOverFive()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Math.Abs(Math.Abs(line.PerpOffset) - Mm(2000)) < 1e-8 ? 1 : -1),
        };
        DimLine[] lines = [Line(1, 0, length: 10000), Line(2, 2000, length: 10000),
            .. Enumerable.Range(3, 7).Select(id => Line(id, -2000, length: 10000)),
            .. Enumerable.Range(10, 5).Select(id => Line(id, 2000, length: 10000))];
        DimLineJournal.Lines.Clear();
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms(lines, Context(references)).Count);
        Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void EqualFullScoreUsesTraceIdBeforeNeighbourNormal()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, line.OwnBoundaryElementIds.Any(id => id.Value == 2) ? 1 : 0),
        };
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(3, 0), Line(2, 0, -1)], Context(references));
        Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
    }
}
