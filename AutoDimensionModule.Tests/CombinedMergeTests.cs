using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CombinedMergeTests
{
    [Theory]
    [InlineData(1000, 100, 2)]
    [InlineData(1000, 0, 1)]
    [InlineData(1001, 100, 2)]
    [InlineData(1001, 0, 2)]
    public void SameAxisPairsStillRequireMinimumScore(double gapMm, double minScore, int count)
    {
        using var pairMin = new PairMinScoreScope(lineMin: minScore);
        DimLine[] lines = [Line(1, 0, 1000) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] }, Line(2, 1000 + gapMm, 2000 + gapMm) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] }];
        Assert.Equal(count, RoomLineMerger.MergeAcrossRooms(lines, Context()).Count);
    }

    [Fact]
    public void CollinearAndWiderPairsCompeteInTheSameQueue()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => MergeAxisScoreTests.F(line, line.OwnBoundaryElementIds.Any(id => id.Value == 3) && Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1),
        };
        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([Line(1, 0, 1000), Line(2, 1000, 2000), Line(3, 0, 1000, 1500)], Context(references));
        Assert.Single(merged);
        // The collinear #1+#3 has the larger line + pair total.
        Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void StackedNeighbourBeatsEndToEndNeighbourByOverlap()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        DimLineJournal.Lines.Clear();
        var equalPacking = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };
        RoomLineMerger.MergeAcrossRooms([Line(1, 0, 4000), Line(2, 4000, 8000, 500), Line(3, 0, 4000, 500)], Context(equalPacking));
        Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void LineAndPairMinimumsAreIndependent()
    {
        using var pairMin = new PairMinScoreScope();
        var line = new DimLineScore(1, 1, 0, CollisionCount: 5) { MeanDensity = 0.5 };
        var pair = new DimPairScore(1, 1) { Collinearity = 1 };
        DimensionThresholds.MergeLineMinScore = 3;
        DimensionThresholds.MergePairMinScore = 3;
        Assert.StartsWith("line-score 2.5<3", RoomLineMerger.GetScoreRejectionReason(line, pair));
        DimensionThresholds.MergeLineMinScore = 2;
        Assert.Null(RoomLineMerger.GetScoreRejectionReason(line, pair));
        DimensionThresholds.MergePairMinScore = 4;
        Assert.StartsWith("pair-score 3<4", RoomLineMerger.GetScoreRejectionReason(line, pair));
    }


    [Fact]
    public void MergeSkipsThreeCoefficientsAndFinalLinesGetFullScore()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        int packed = 0;
        var references = new DimensionReferenceCounter
        {
            PackingResult = line =>
            {
                packed++;
                return MergeAxisScoreTests.F(line, 1);
            },
        };
        DimLine perpendicular = new(new XYZ(0, 1, 0), new XYZ(-1, 0, 0), UnitManager.MmToFoot(300), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(-1000), [])
        {
            TraceId = 4,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(4)],
        };

        // Crowding is not measured during the merge, so a line 300 mm from the label centre no longer refuses it.
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, 1000), Line(2, 1000, 2000), perpendicular], Context(references));
        Assert.Equal(2, result.Count);

        // Packing ran only for the final lines, which carry the full score for the later stages.
        Assert.Equal(result.Count, packed);
        Assert.All(result, static line => Assert.False(line.Score!.Value.ForMerge));
        Assert.NotEqual(0, result.First(line => line.TraceId != 4).Score!.Value.Crowding);
    }

    [Fact]
    public void TieBreakPrefersSmallerTraceIdsIndependentOfInputOrder()
    {
        var line = Line(10, 0, 1000) with { Score = new DimLineScore(1, 1, 0) };
        var pair = new DimPairScore(1, 1);

        // MinTraceId decides: optionA (MinTraceId: 1) beats optionB (MinTraceId: 2) regardless of order
        var optionA = new RoomLineMerger.JoinOption(0, 1, MinTraceId: 1, MaxTraceId: 4, line, "join", pair);
        var optionB = new RoomLineMerger.JoinOption(2, 3, MinTraceId: 2, MaxTraceId: 3, line, "join", pair);
        Assert.Equal(optionA, RoomLineMerger.SelectBestMerge([optionA, optionB]));
        Assert.Equal(optionA, RoomLineMerger.SelectBestMerge([optionB, optionA]));

        // MaxTraceId decides tie on MinTraceId: optionC (MaxTraceId: 3) beats optionD (MaxTraceId: 4) regardless of order
        var optionC = new RoomLineMerger.JoinOption(0, 1, MinTraceId: 1, MaxTraceId: 3, line, "join", pair);
        var optionD = new RoomLineMerger.JoinOption(2, 3, MinTraceId: 1, MaxTraceId: 4, line, "join", pair);
        Assert.Equal(optionC, RoomLineMerger.SelectBestMerge([optionC, optionD]));
        Assert.Equal(optionC, RoomLineMerger.SelectBestMerge([optionD, optionC]));
    }

    private static DimLineContext Context(DimensionReferenceCounter? references = null) => new(new View(), references ?? new(), [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to, double offsetMm = 0) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(from), UnitManager.MmToFoot(to), UnitManager.MmToFoot(offsetMm), [])
    {
        TraceId = id,
        Weight = BoundaryWeight.Brickwork,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}