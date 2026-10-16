using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeCountScoreTests
{
    [Fact]
    public void NewLinesStartAtZeroAndCopiesKeepTheirCount()
    {
        Assert.Equal(0, Line(1, 0).MergeCount);
        DimLine original = Line(1, 0) with { MergeCount = 7 };
        DimLine copy = original with { PerpOffset = Mm(100) };
        Assert.Equal(7, copy.MergeCount);
        Assert.Equal(7, Context(new DimensionReferenceCounter()).Fresh(copy).MergeCount);
        Assert.Equal(7, original.MergeCount);
    }

    [Theory]
    [InlineData(0, 0, "0")]
    [InlineData(2, 3, "0.5")]
    [InlineData(4, 5, "0.9")]
    [InlineData(4, 6, "1")]
    [InlineData(7, 8, "1")]
    public void PairCoefficientUsesParentCountsAndSaturates(int leftCount, int rightCount, string coefficient)
    {
        DimLineJournal.Lines.Clear();
        DimLine left = Line(1, 0) with { MergeCount = leftCount };
        DimLine right = Line(2, 0) with { MergeCount = rightCount };
        DimLine merged = Assert.Single(RoomLineMerger.Merge([left, right], Context(new DimensionReferenceCounter())));
        Assert.Equal(leftCount + rightCount + 1, merged.MergeCount);
        string entry = Assert.Single(DimLineJournal.Lines, text => text.Contains("→"));
        Assert.Contains("MergeCoefficient=" + coefficient + ")", entry);
        Assert.DoesNotContain("ReachShare", entry);
        Assert.DoesNotContain(" reach ", entry);
        Assert.Equal(leftCount, left.MergeCount);
        Assert.Equal(rightCount, right.MergeCount);
    }

    [Fact]
    public void QueueMergesAccumulateHistory()
    {
        DimLine[] lines = [Line(1, 0), Line(2, 0), Line(3, 0), Line(4, 0)];
        DimLine merged = Assert.Single(RoomLineMerger.Merge(lines, Context(new DimensionReferenceCounter())));
        Assert.Equal(3, merged.MergeCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InsideRoomMergesAccumulateBothParents(bool smallRoom)
    {
        DimLine[] lines = [Line(1, 0) with { MergeCount = 2 }, Line(2, 0) with { MergeCount = 3 }, Line(3, 0)];
        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom(lines, Context(new DimensionReferenceCounter()),
            300, 300, smallRoom));
        Assert.Equal(7, merged.MergeCount);
    }

    [Theory]
    [InlineData(0.4, 3)]
    [InlineData(0.6, 2)]
    [InlineData(0.5, 2)]
    public void CoefficientCompetesWithBaseScoreAndTiesKeepTraceOrder(double difference, int winner)
    {
        using var pairMin = new PairMinScoreScope();
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => F(line, Math.Abs(Math.Abs(line.PerpOffset) - Mm(2000)) < 1e-8
                ? line.PerpOffset > 0 ? 1 : 1 - difference
                : -1),
        };
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0, length: 10000), Line(2, 2000, length: 10000),
            Line(3, -2000, length: 10000) with { MergeCount = 5 }], Context(references));
        Assert.Contains("#1+#" + winner, DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void CoefficientCannotRescueBaseScoreBelowMinimumAndEqualityPasses()
    {
        double saved = DimensionThresholds.MergeMinScore;
        try
        {
            // Coincident lines: all seven pair factors are 1; result factors are 0.
            DimLine[] lines = [Line(1, 0) with { MergeCount = 5 }, Line(2, 0) with { MergeCount = 5 }];
            double baseScore = Context(new DimensionReferenceCounter()).Fresh(lines[0]).Score!.Value.Total + 7;
            DimensionThresholds.MergeMinScore = baseScore + 0.5;
            Assert.Equal(2, RoomLineMerger.Merge(lines, Context(new DimensionReferenceCounter())).Count);
            Assert.All(lines, line => Assert.Equal(5, line.MergeCount));
            DimensionThresholds.MergeMinScore = baseScore;
            Assert.Equal(11, Assert.Single(RoomLineMerger.Merge(lines, Context(new DimensionReferenceCounter()))).MergeCount);
        }
        finally
        {
            DimensionThresholds.MergeMinScore = saved;
        }
    }

    [Fact]
    public void MaximumCoefficientCannotOverrideGeometry()
    {
        DimLine left = Line(1, 0) with { MergeCount = 10 };
        DimLine right = Line(2, 0) with { Direction = XYZ.BasisY, ShiftNormal = new XYZ(-1, 0, 0), MergeCount = 10 };
        Assert.Equal(2, RoomLineMerger.Merge([left, right], Context(new DimensionReferenceCounter())).Count);
    }

    [Fact]
    public void SaturatedCoefficientUsesTraceIdInsteadOfLargerCount()
    {
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0), Line(3, 0) with { MergeCount = 15 },
            Line(2, 0) with { MergeCount = 10 }], Context(new DimensionReferenceCounter()));
        Assert.Contains("#1+#2", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void FutureNeighboursDoNotChangeTheWinningPosition()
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
        List<DimLine> result = RoomLineMerger.Merge([Line(1, 0, length: 10000), Line(2, 1000, length: 10000),
            Line(3, -2000, length: 10000), Line(4, -2000, length: 10000)], Context(references));
        string first = DimLineJournal.Lines.First(text => text.Contains("→"));
        Assert.Contains("#1+#2", first);
        Assert.Contains("MergeCoefficient=0)", first);
        DimLine merged = Assert.Single(result, line => line.OwnBoundaryElementIds.Any(id => id.Value == 1));
        Assert.Equal(1000, RevitUtils.Helpers.UnitManager.FootToWholeMm(merged.PerpOffset));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MaximumCoefficientCannotRescueComponentBelowMinimum(bool lineMinimum)
    {
        double savedLine = DimensionThresholds.MergeLineMinScore;
        double savedPair = DimensionThresholds.MergePairMinScore;
        try
        {
            DimLine[] lines = [Line(1, 0) with { MergeCount = 10 }, Line(2, 0) with { MergeCount = 10 }];
            if (lineMinimum)
            {
                DimensionThresholds.MergeLineMinScore = Context(new DimensionReferenceCounter()).Fresh(lines[0]).Score!.Value.Total + 0.5;
            }
            else
            {
                DimensionThresholds.MergePairMinScore = 7.5;
            }

            DimLineJournal.Lines.Clear();
            Assert.Equal(2, RoomLineMerger.Merge(lines, Context(new DimensionReferenceCounter())).Count);
            Assert.Contains(DimLineJournal.Lines, text => text.Contains(lineMinimum ? "line-score " : "pair-score "));
        }
        finally
        {
            DimensionThresholds.MergeLineMinScore = savedLine;
            DimensionThresholds.MergePairMinScore = savedPair;
        }
    }
}
