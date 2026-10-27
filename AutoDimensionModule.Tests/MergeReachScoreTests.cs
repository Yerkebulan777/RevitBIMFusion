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
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void ContinuationCountAddsNoBonusAndIndistinguishablePartnersKeepParents(int continuations)
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(Enumerable.Range(1, continuations + 2).Select(id => Line(id, 0)).ToArray(),
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, 1) }));
        Assert.Equal(continuations == 0 ? 1 : continuations + 2, result.Count);
        if (continuations == 0)
        {
            Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
        else
        {
            Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("→"));
        }
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("ReachShare") || text.Contains(" reach "));
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(1.1)]
    public void GloballyBetterCollinearPairWinsBeforeAnyHeadSpecificPartner(double difference)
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
        Assert.Contains("#3+#4", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void PositionIsChosenByScoreWithoutContinuationBonus()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, line.OwnBoundaryElementIds.Count > 2 ? -1
                : line.OwnBoundaryElementIds.Any(id => id.Value == 2)
                ? line.PerpOffset >= Mm(999) ? 1 : line.PerpOffset >= Mm(499) ? 0.8 : 0.6
                : -1),
        };
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 10000), Line(2, 1000, length: 10000),
            Line(3, -2000, length: 10000), Line(4, -2000, length: 10000)], Context(references));
        string first = DimLineJournal.Lines.First(text => text.Contains("→"));
        Assert.Contains("#1+#2", first);
        Assert.Equal(1000, RevitUtils.Helpers.UnitManager.FootToWholeMm(result.Single(line => line.OwnBoundaryElementIds.Any(id => id.Value == 1)).PerpOffset));
    }

    [Fact]
    public void PairBelowMinimumIsRejected()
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
    public void EqualPartnersWithPreferredNormalDoNotUseTraceId()
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, line.OwnBoundaryElementIds.Any(id => id.Value == 2) ? 1 : 0),
        };
        DimLineJournal.Lines.Clear();
        Assert.Equal(3, RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(3, 0), Line(2, 0, -1)], Context(references)).Count);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("→"));
    }
}
