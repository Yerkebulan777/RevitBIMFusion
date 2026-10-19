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
        using var pairMin = new PairMinScoreScope();
        double saved = DimensionThresholds.MergeMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = minScore;
            // Общая грань двух линий (SharedFaces = 1): без неё пара 4,56 не набирает минимум 5.
            DimLine[] lines = [Line(1, 0, 1000) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] }, Line(2, 1000 + gapMm, 2000 + gapMm) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] }];
            Assert.Equal(count, RoomLineMerger.Merge(lines, Context()).Count);
        }
        finally
        {
            DimensionThresholds.MergeMinScore = saved;
        }
    }

    [Fact]
    public void CollinearAndWiderPairsCompeteInTheSameQueue()
    {
        using var pairMin = new PairMinScoreScope();
        double saved = DimensionThresholds.MergeMinScore;
        double savedLineMin = DimensionThresholds.MergeLineMinScore;
        double savedPairMin = DimensionThresholds.MergePairMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = 0;
            DimensionThresholds.MergeLineMinScore = 0;
            DimensionThresholds.MergePairMinScore = 0;
            var references = new DimensionReferenceCounter
            {
                PackingResult = line => MergeAxisScoreTests.F(line, line.OwnBoundaryElementIds.Any(id => id.Value == 3) ? 1 : -1),
            };
            DimLineJournal.Lines.Clear();
            List<DimLine> merged = RoomLineMerger.Merge([Line(1, 0, 1000), Line(2, 1000, 2000), Line(3, 0, 1000, 1500)], Context(references));
            Assert.Single(merged);
            Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
            Assert.Contains(DimLineJournal.Lines, text => text.Contains("alt #2"));
        }
        finally
        {
            DimensionThresholds.MergeMinScore = saved;
            DimensionThresholds.MergeLineMinScore = savedLineMin;
            DimensionThresholds.MergePairMinScore = savedPairMin;
        }
    }

    // Коэффициент o: два соседа с одинаковым охватом, у соседа с меньшим TraceId (#2) линия лишь стыкуется торцом, у #3 лежит над головой.
    // Без Overlap счёт равный и победил бы #2 (меньший TraceId); с Overlap побеждает #3.
    [Fact]
    public void StackedNeighbourBeatsEndToEndNeighbourByOverlap()
    {
        using var pairMin = new PairMinScoreScope();
        double savedMin = DimensionThresholds.MergeMinScore;
        double savedLine = DimensionThresholds.MergeLineMinScore;
        double savedPair = DimensionThresholds.MergePairMinScore;
        try
        {
            DimensionThresholds.MergeMinScore = 0;
            DimensionThresholds.MergeLineMinScore = 0;
            DimensionThresholds.MergePairMinScore = 0;
            DimLineJournal.Lines.Clear();
            // Равный f: иначе #3 над #1 теснит родителя #1 пары #1+#2, и та выигрывает запасом, а не o.
            var equalPacking = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, 0) };
            RoomLineMerger.Merge([Line(1, 0, 4000), Line(2, 4000, 8000, 500), Line(3, 0, 4000, 500)], Context(equalPacking));
            Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
        }
        finally
        {
            DimensionThresholds.MergeMinScore = savedMin;
            DimensionThresholds.MergeLineMinScore = savedLine;
            DimensionThresholds.MergePairMinScore = savedPair;
        }
    }

    // Пороги линии и пары независимы: линия 2,5 отказывает при пороге линии 3 и проходит при 2, порог пары остаётся 3.
    [Fact]
    public void LineAndPairMinimumsAreIndependent()
    {
        using var pairMin = new PairMinScoreScope();
        double savedLine = DimensionThresholds.MergeLineMinScore;
        double savedPair = DimensionThresholds.MergePairMinScore;
        try
        {
            var line = new DimLineScore(1, 1, 0.5, double.PositiveInfinity, CrowdedCount: 1, CollisionCount: 10);
            var pair = new DimPairScore(1, 1, 1);
            DimensionThresholds.MergeLineMinScore = 3;
            DimensionThresholds.MergePairMinScore = 3;
            Assert.StartsWith("line-score 2.5<3", RoomLineMerger.ScoreMiss(line, pair, default, 0));
            DimensionThresholds.MergeLineMinScore = 2;
            Assert.Null(RoomLineMerger.ScoreMiss(line, pair, default, 0));
            DimensionThresholds.MergePairMinScore = 4;
            Assert.StartsWith("pair-score 3<4", RoomLineMerger.ScoreMiss(line, pair, default, 0));
        }
        finally
        {
            DimensionThresholds.MergeLineMinScore = savedLine;
            DimensionThresholds.MergePairMinScore = savedPair;
        }
    }

    [Fact]
    public void SameAxisNeighbourWinsWhenAbsoluteProximityIsEqual()
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        var equalPacking = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, 1) };
        RoomLineMerger.Merge([Line(1, 0, 4000), Line(2, 0, 4000, 100), Line(3, 0, 4000)], Context(equalPacking));
        Assert.Contains("#1+#3", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    private static DimLineContext Context(DimensionReferenceCounter? references = null) => new(new View(), references ?? new(), [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to, double offsetMm = 0) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(from), UnitManager.MmToFoot(to), UnitManager.MmToFoot(offsetMm), [])
    {
        TraceId = id,
        Weight = BoundaryWeight.Brickwork,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}