using System.Globalization;
using System.Text.RegularExpressions;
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
    [InlineData(2000, 1)]
    [InlineData(4000, 0)]
    public void WallBetweenPenalizesButDoesNotForbidMerge(int overlapMm, double penalty)
    {
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(overlapMm), 0, 100);
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };

        Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, [wall])));
        Assert.True(LogsWallBetween(penalty), string.Join("\n", DimLineJournal.Lines));
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("wall-between"));
    }

    [Theory]
    [InlineData(2000, 1)]
    [InlineData(4000, 2)]
    public void PenaltyCountsBeforePairMinimum(int overlapMm, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope();
        double saved = DimensionThresholds.MergePairMinScore;
        try
        {
            DimensionThresholds.MergePairMinScore = 6.25;
            DimLineJournal.Lines.Clear();
            PlanWallAxes.Axis[] walls =
            [
                new(new XYZ(0, Mm(400), 0), XYZ.BasisX, Mm(overlapMm), 0, 100),
                new(new XYZ(0, Mm(600), 0), XYZ.BasisX, Mm(overlapMm), 0, 101),
            ];
            var references = new DimensionReferenceCounter
            {
                PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1),
                Faces = _ => [new([new XYZ(12, 7, 4)], 42, WitnessHost.Crossing)],
            };

            int count = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, walls)).Count;
            Assert.True(expectedCount == count, string.Join("\n", DimLineJournal.Lines));
            if (expectedCount == 2)
            {
                Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" + WallBetween=-1")
                    && text.Contains("WallBetween(ids 100,101, count 2)"));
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
        DimPairScore score = new(1, 1) { WallBetween = -1 };
        Assert.Equal(1, score.Total, 9);
        Assert.Contains(" + WallBetween=-1", score.FormatFactors());
        DimLineJournal.Lines.Clear();
        RoomLineMerger.MergeAcrossRooms([Line(1, 0), Line(2, 100)], Context(new DimensionReferenceCounter()));
        string legend = Assert.Single(DimLineJournal.Lines, text => text.Contains("Factors"));
        foreach (string label in new[] { "gap=", "own=", "area=", "stepDens=", "meanDens=", "clash=", "crowd=", "Rooms=", "prop=", "EndGap=", "Overlap=", "Shift=", "mass=", "Collinearity=", "Common=", "faces=", "WallBetween=", "Center=" })
        {
            Assert.Contains(label, legend);
        }
        Assert.Contains("clash stays out of the line gate", legend);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void PenaltyUsesBothParentsInOneBasis(bool reverse, bool opposing, bool vertical)
    {
        using var pairMin = new PairMinScoreScope(maxPerp: 3000);
        DimLine first = Line(1, 0, length: 1500);
        DimLine second = Line(2, 1000, length: 4000) with { AlongMin = Mm(500) };
        if (opposing)
        {
            second = second with { ShiftNormal = XYZ.BasisY.Negate(), PerpOffset = -second.PerpOffset };
        }
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(3000), 0, 100);
        if (vertical)
        {
            first = first with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };
            second = second with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };
            wall = wall with { Start = new XYZ(Mm(500), 0, 0), Direction = XYZ.BasisY };
        }
        DimLineJournal.Lines.Clear();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };
        RoomLineMerger.MergeAcrossRooms(reverse ? [second, first] : [first, second], Context(references, [wall]));
        Assert.True(LogsWallBetween(0), string.Join("\n", DimLineJournal.Lines));
    }

    [Theory]
    [InlineData(2000, 1)]
    [InlineData(3100, 0)]
    public void CoverageUsesUnion(int secondLength, double expected)
    {
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, Mm(500), 0), XYZ.BasisX, Mm(1000), 0, 100),
            new(new XYZ(Mm(900), Mm(500), 0), XYZ.BasisX, Mm(secondLength), 0, 101),
        ];
        using var pairMin = new PairMinScoreScope();
        DimLineJournal.Lines.Clear();
        var references = new DimensionReferenceCounter { PackingResult = line => F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };
        Assert.Single(RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 4000), Line(2, 1000, length: 4000)], Context(references, walls)));
        Assert.True(LogsWallBetween(expected), string.Join("\n", DimLineJournal.Lines));
    }

    // Значение коэффициента из журнала числом: не зависит от формата и культуры.
    private static bool LogsWallBetween(double expected) => DimLineJournal.Lines.Any(text =>
        Regex.Match(text, @" \+ WallBetween=(-?\d+(?:[.,]\d+)?) \+ ") is { Success: true } match
        && Math.Abs(double.Parse(match.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) - expected) < 0.005);
}
