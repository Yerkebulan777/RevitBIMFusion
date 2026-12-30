using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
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
    public void ContinuationCountAddsNoBonusAndIndistinguishablePartnersStillMerge(int continuations)
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(Enumerable.Range(1, continuations + 2).Select(id => Line(id, 0)).ToArray(),
            Context(new DimensionReferenceCounter { PackingResult = line => F(line, 1) }));
        Assert.Single(result);
        Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("ReachShare") || text.Contains(" reach "));
    }

    [Fact]
    public void GloballyBetterCollinearPairWinsBeforeAnyHeadSpecificPartner()
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 10000), Line(2, 2000, length: 10000),
            Line(3, -2000, length: 10000), Line(4, -2000, length: 10000)], Context(new DimensionReferenceCounter()));
        Assert.Contains("#3+#4", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

}
