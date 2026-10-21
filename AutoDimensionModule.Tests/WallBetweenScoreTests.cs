using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class WallBetweenScoreTests
{
    [Theory]
    [InlineData(1000, 0)]
    [InlineData(1001, -1)]
    [InlineData(4000, -1)]
    public void WallBetweenPenalizesButDoesNotForbidMerge(int overlapMm, int penalty)
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(overlapMm), 0, 100);
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, 1) };

        Assert.Single(RoomLineMerger.Merge([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, [wall])));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" + WallBetween=" + penalty + " + Unique="));
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("wall-between"));
    }

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(1001, 2)]
    public void PenaltyCountsBeforePairMinimum(int overlapMm, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope();
        double saved = DimensionThresholds.MergePairMinScore;
        try
        {
            // Общие опоры добавляют 0,5, Unique — 1: порог оставляет сценарии по разные стороны штрафа WallBetween.
            DimensionThresholds.MergePairMinScore = 5;
            DimLineJournal.Lines.Clear();
            PlanWallAxes.Axis wall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(overlapMm), 0, 100);
            // Грань общая у родителей и результата; родители из учёта исключены, поэтому Unique = 1.
            var references = new DimensionReferenceCounter
            {
                PackingResult = line => F(line, 1),
                Faces = _ => [new([new XYZ(12, 7, 4)], 42, WitnessHost.Crossing)],
            };

            int count = RoomLineMerger.Merge([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, [wall])).Count;
            Assert.True(expectedCount == count, string.Join("\n", DimLineJournal.Lines));
            if (expectedCount == 2)
            {
                Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" + WallBetween=-1"));
            }
        }
        finally
        {
            DimensionThresholds.MergePairMinScore = saved;
        }
    }

    [Fact]
    public void PenaltyEntersTotalOnceAndIsExplainedInOneLegend()
    {
        DimPairScore score = new(1, 1, 1) { WallBetween = -1 };
        Assert.Equal(2, score.Total, 9);
        Assert.Contains(" + WallBetween=-1", score.Factors());
        DimLineJournal.Lines.Clear();
        RoomLineMerger.Merge([Line(1, 0), Line(2, 100)], Context(new DimensionReferenceCounter()));
        string legend = Assert.Single(DimLineJournal.Lines, text => text.Contains("Коэффициенты"));
        foreach (string label in new[] { "g=", "o=", "a=", "c=", "d=", "k=", "Rooms=", "Proportion=", "Unique=", "Overlap=", "Shift=", "Length=", "Proximity=", "DensityRows=", "TextMargin=", "Collinearity=", "Common=", "faces=", "WallBetween=", "ReachShare=" })
        {
            Assert.Contains(label, legend);
        }
        Assert.Contains("вне суммы", legend);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void PenaltyUsesBothParentsInOneBasis(bool reverse, bool opposing, bool vertical)
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Line(1, 0, length: 1500);
        DimLine second = Line(2, 1000, length: 4000) with { AlongMin = Mm(500) };
        if (opposing)
        {
            second = second with { ShiftNormal = XYZ.BasisY.Negate(), PerpOffset = -second.PerpOffset };
        }
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(1200), 0, 100);
        if (vertical)
        {
            first = first with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };
            second = second with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };
            wall = wall with { Start = new XYZ(Mm(500), 0, 0), Direction = XYZ.BasisY };
        }
        DimLineJournal.Lines.Clear();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, 1) };
        RoomLineMerger.Merge(reverse ? [second, first] : [first, second], Context(references, [wall]));
        Assert.Contains(DimLineJournal.Lines, text => text.Contains(" + WallBetween=-1 + Unique="));
    }

    [Theory]
    [InlineData(600, 0)]
    [InlineData(601, -1)]
    public void CoverageUsesUnionAndSettings(int secondLength, int expected)
    {
        double saved = DimensionThresholds.WallBetweenMaxMm;
        try
        {
            DimensionThresholds.WallBetweenMaxMm = 1500;
            PlanWallAxes.Axis[] walls =
            [
                new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(1000), 0, 100),
                new(new XYZ(Mm(900), Mm(500), 0), XYZ.BasisX, Mm(secondLength), 0, 101),
            ];
            using var pairMin = new PairMinScoreScope();
            DimLineJournal.Lines.Clear();
            var references = new DimensionReferenceCounter { PackingResult = line => F(line, 1) };
            Assert.Single(RoomLineMerger.Merge([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, walls)));
            Assert.Contains(DimLineJournal.Lines, text => text.Contains(" + WallBetween=" + expected + " + Unique="));
        }
        finally
        {
            DimensionThresholds.WallBetweenMaxMm = saved;
        }
    }
}
