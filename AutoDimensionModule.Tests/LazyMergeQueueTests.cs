using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class LazyMergeQueueTests
{
    [Fact]
    public void ZeroTieMarginStillIncludesExactBest()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        double saved = DimensionThresholds.DimLineScoreTieShare;
        DimensionThresholds.DimLineScoreTieShare = 0;
        try
        {
            DimLineScore score = new(1, 1, 1, 1000);
            Assert.Equal(0, DimLineScore.Compare(score, score));
            Assert.Single(RoomLineMerger.MergeAcrossRooms([MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 0)], MergeAxisScoreTests.Context(new())));
        }
        finally
        {
            DimensionThresholds.DimLineScoreTieShare = saved;
        }
    }

    [Fact]
    public void DuplicatesContributeToPairMinimumExactlyOnce()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: 4);
        var pair = new DimPairScore(1, 1) { Duplicates = 1, Collinearity = 1 };
        Assert.Equal(4, pair.Total);
        Assert.Null(RoomLineMerger.ScoreRejection(default, pair)?.Text);
        Assert.StartsWith("pair-score", RoomLineMerger.ScoreRejection(default, pair with { Duplicates = 0.99 })?.Text);
    }

    [Fact]
    public void CheapBoundsDominateEveryMergeCoefficient()
    {
        var references = new DimensionReferenceCounter { CollisionCount = 9 };
        DimLineContext context = MergeAxisScoreTests.Context(references);
        foreach (double offset in new[] { 0d, 100, 750, 1500 })
        {
            DimLine line = MergeAxisScoreTests.Line(1, offset, length: 4000);
            DimLineScore upper = context.CalculateMergeScoreUpperBound(line);
            DimLineScore actual = context.PrepareAndScoreLine(line).Score!.Value;
            Assert.True(upper.Total >= actual.Total);
            Assert.True(upper.Proportion + upper.Mass >= actual.Proportion + actual.Mass);
        }
    }

    [Fact]
    public void GateBoundCoversOwnWalls()
    {
        PlanWallAxes.Axis own = new(new XYZ(0, MergeAxisScoreTests.Mm(-500), 0), XYZ.BasisX, MergeAxisScoreTests.Mm(10000), 0, 1);
        DimLineContext context = MergeAxisScoreTests.Context(new DimensionReferenceCounter(), own: [own]);
        foreach (double offset in new[] { 0d, 100, 750, 1500 })
        {
            DimLine line = MergeAxisScoreTests.Line(1, offset, length: 4000);
            DimLineScore upper = context.CalculateMergeScoreUpperBound(line);
            DimLineScore actual = context.PrepareAndScoreLine(line).Score!.Value;
            Assert.NotNull(actual.OwnWall);
            // Mass is optimistic (weight share +1): the merged line re-resolves its weight after the merge.
            Assert.True(upper.Total >= actual.Total);
        }
    }

    [Fact]
    public void EqualPartnersStillMergeRegardlessOfInputOrder()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine[] lines = [MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 0), MergeAxisScoreTests.Line(3, 0)];
        Assert.Single(RoomLineMerger.MergeAcrossRooms(lines, MergeAxisScoreTests.Context(new())));
        Assert.Single(RoomLineMerger.MergeAcrossRooms(lines.AsEnumerable().Reverse().ToArray(), MergeAxisScoreTests.Context(new())));
    }

    [Fact]
    public void EqualAxesWithEqualNormalsMergeAtTheSamePositionInBothInputOrders()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine[] lines = [MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 100)];
        var references = new DimensionReferenceCounter();
        DimLine forward = Assert.Single(RoomLineMerger.MergeAcrossRooms(lines, MergeAxisScoreTests.Context(references)));
        DimLine backward = Assert.Single(RoomLineMerger.MergeAcrossRooms(lines.AsEnumerable().Reverse().ToArray(), MergeAxisScoreTests.Context(references)));
        Assert.Equal(forward.PerpOffset, backward.PerpOffset);
    }

    [Fact]
    public void IndependentEqualPairsMergeInAnyEnumerationOrder()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine a = MergeAxisScoreTests.Line(1, 0);
        DimLine b = MergeAxisScoreTests.Line(2, 0);
        DimLine c = MergeAxisScoreTests.Line(3, 0) with { AlongMin = 100, AlongMax = 100 + a.Length };
        DimLine d = c with { TraceId = 4, OwnBoundaryElementIds = [new ElementId(4)] };
        var references = new DimensionReferenceCounter();
        Assert.Equal(2, RoomLineMerger.MergeAcrossRoomsExhaustively([d, c, b, a], MergeAxisScoreTests.Context(references)).Count);
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([a, b, c, d], MergeAxisScoreTests.Context(references)).Count);
    }

    [Fact]
    public void ProvedLoserSkipsHeavyWorkUntilTheNextMutation()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine a = MergeAxisScoreTests.Line(1, 0, length: 10000) with { Rooms = [new(new ElementId(100), 1)] };
        DimLine b = a with { TraceId = 2, OwnBoundaryElementIds = [new ElementId(2)] };
        DimLine c = MergeAxisScoreTests.Line(3, 0, length: 1000) with { AlongMin = 100, AlongMax = 100 + MergeAxisScoreTests.Mm(1000), Rooms = [new(new ElementId(200), 10000)] };
        DimLine d = c with { TraceId = 4, OwnBoundaryElementIds = [new ElementId(4)] };
        int measurements = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    measurements++;
                }
                return [];
            },
        };
        string[] lazy = Geometry(RoomLineMerger.MergeAcrossRooms([a, b, c, d], MergeAxisScoreTests.Context(references)));
        int lazyCount = measurements;
        measurements = 0;
        string[] full = Geometry(RoomLineMerger.MergeAcrossRoomsExhaustively([a, b, c, d], MergeAxisScoreTests.Context(references)));
        Assert.Equal(full, lazy);
        Assert.True(lazyCount < measurements);
    }

    [Theory]
    [InlineData(10, -100)]
    [InlineData(-100, 10)]
    public void EachImpossibleMinimumSkipsHeavyMergedMeasurements(double lineMin, double pairMin)
    {
        using var minimums = new PairMinScoreScope(lineMin, pairMin);
        int measured = 0;
        var references = new DimensionReferenceCounter
        {
            Faces = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    measured++;
                }
                return [];
            },
        };
        Assert.Equal(2, RoomLineMerger.MergeAcrossRooms([MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 100)], MergeAxisScoreTests.Context(references)).Count);
        Assert.Equal(0, measured);
    }

    [Fact]
    public void GapStepMovesOffMidpointWhenProportionPrefersIt()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        PlanWallAxes.Axis Wall(double offset) => new(new XYZ(-10, MergeAxisScoreTests.Mm(offset), 0), XYZ.BasisX, 100, 0, 900);
        PlanWallAxes.Axis[] walls = [Wall(-2000), Wall(4000)];
        DimLine[] lines = [MergeAxisScoreTests.Line(1, 0, length: 4000), MergeAxisScoreTests.Line(2, 2000, length: 4000)];
        var references = new DimensionReferenceCounter();
        foreach (DimLine[] order in new[] { lines, lines.AsEnumerable().Reverse().ToArray() })
        {
            DimLine result = Assert.Single(RoomLineMerger.MergeAcrossRooms(order, MergeAxisScoreTests.Context(references, walls)));
            // The midpoint line gate is below the ceiling, so the ladder keeps going: the 400 mm gap step lands
            // at y=400, where the golden-ratio Proportion to both walls outscores the centered and parent axes.
            Assert.Equal(400, RevitUtils.Helpers.UnitManager.FootToWholeMm(result.PerpOffset));
        }
    }

    [Fact]
    public void EnumeratePlanAxisOffsetsReturnsParentsMidpointAndFloorLast()
    {
        MergeFrame pair = MergeFrame.Create(MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 2000));

        double[] offsetsMm = [.. RoomMergePair.EnumeratePlanAxisOffsets(pair)
            .Select(RevitUtils.Helpers.UnitManager.FootToWholeMm)];

        Assert.Equal([2000.0, 1000.0, 0.0], offsetsMm);
        // The wall floor axis joins as the last candidate, so a tied score keeps a parent axis.
        Assert.Equal([2000.0, 1000.0, 0.0, -300.0], RoomMergePair.EnumeratePlanAxisOffsets(pair, RevitUtils.Helpers.UnitManager.MmToFoot(-300))
            .Select(RevitUtils.Helpers.UnitManager.FootToWholeMm));
    }

    [Fact]
    public void LazyQueueMatchesFullGreedyEnumerationAfterEveryMerge()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        var random = new Random(713);
        for (int sample = 0; sample < 30; sample++)
        {
            DimLine[] lines = [.. Enumerable.Range(1, 5).Select(id => MergeAxisScoreTests.Line(id, random.Next(0, 1600), length: random.Next(1000, 5000)))];
            var references = new DimensionReferenceCounter
            {
                PackingResult = line => MergeAxisScoreTests.F(line, Math.Cos(line.PerpOffset * 2.7)),
            };
            DimLineJournal.Lines.Clear();
            string[] lazy = Geometry(RoomLineMerger.MergeAcrossRooms(lines, MergeAxisScoreTests.Context(references)));
            string lazyJoins = string.Join("\n", DimLineJournal.Lines.Where(static line => line.Contains("→")));
            DimLineJournal.Lines.Clear();
            string[] full = Geometry(RoomLineMerger.MergeAcrossRoomsExhaustively(lines, MergeAxisScoreTests.Context(references)));
            string fullJoins = string.Join("\n", DimLineJournal.Lines.Where(static line => line.Contains("→")));
            Assert.True(full.SequenceEqual(lazy), "sample " + sample + "\nlazy " + lazyJoins + "\nfull " + fullJoins);
        }
    }

    [Theory]
    [InlineData(-100, -100)]
    [InlineData(3, 3)]
    [InlineData(2, 4)]
    public void LazyQueueMatchesFullScheduleWithChangingSharedSupportsAndWalls(double lineMin, double pairMin)
    {
        using var minimums = new PairMinScoreScope(lineMin, pairMin);
        var random = new Random(951);
        PlanWallAxes.Axis Wall(double offset) => new(new XYZ(-10, MergeAxisScoreTests.Mm(offset), 0), XYZ.BasisX, 100, 0, 900);
        PlanWallAxes.Axis[] walls = [Wall(-2000), Wall(4000)];
        for (int sample = 0; sample < 15; sample++)
        {
            DimLine[] lines = [.. Enumerable.Range(1, 5).Select(id => MergeAxisScoreTests.Line(id, random.Next(0, 1800), length: random.Next(1500, 5000)))];
            var references = new DimensionReferenceCounter
            {
                Faces = line => [.. line.OwnBoundaryElementIds.SelectMany(id => new[]
                {
                    new DimLineMeasurement.Face([new XYZ(0.3, 0, 0)], 100 + id.Value % 3, WitnessHost.Crossing),
                    new DimLineMeasurement.Face([new XYZ(1.3, 0, 0)], 100 + id.Value % 3, WitnessHost.Crossing),
                })],
                PackingResult = line => MergeAxisScoreTests.F(line, Math.Cos(line.PerpOffset * 2.7)),
            };
            string[] lazy = Geometry(RoomLineMerger.MergeAcrossRooms(lines, MergeAxisScoreTests.Context(references, walls)));
            string[] full = Geometry(RoomLineMerger.MergeAcrossRoomsExhaustively(lines, MergeAxisScoreTests.Context(references, walls)));
            Assert.Equal(full, lazy);
            Assert.Equal(lazy, Geometry(RoomLineMerger.MergeAcrossRooms(lines.AsEnumerable().Reverse().ToArray(), MergeAxisScoreTests.Context(references, walls))));
        }
    }

    [Fact]
    public void CoefficientFormulasRespectTheBoundsUsedByTheQueue()
    {
        foreach (double distance in new[] { -1000d, 0, 50, 150, 500, 1000, 1500, 3000, 10000, 1000000 })
        {
            DimLineScore line = DimLineScore.Calculate((int)distance, [Math.Abs(distance)], DimensionReferenceDensity.MeasureSpacing([0, Math.Abs(distance)]), 2, Math.Abs(distance)) with
            {
                OwnWall = DimLineScore.OwnWallShare(Math.Abs(distance)),
                CollisionCount = (int)Math.Abs(distance),
                Mass = DimLineScore.MassShare(distance, BoundaryWeight.Invisible),
                Proportion = DimLineScore.ProportionShare(Math.Abs(distance), 1000),
            };
            double[] coefficients = [line.Gap, line.OwnWall ?? 0, line.Area, line.StepDensity, line.MeanDensity, line.Collision, line.Mass, line.Proportion, DimPairScore.CenterShare(distance),
                DimPairScore.CollinearityShare(distance), DimPairScore.OverlapShare(distance, 1000),
                DimPairScore.RoomsShare(true, true, false), DimPairScore.ShiftShare(BoundaryWeight.Brickwork, BoundaryWeight.Brickwork, false),
                DimPairScore.ShiftShare(BoundaryWeight.Brickwork, BoundaryWeight.Insulation, true), DimPairScore.CommonShare(0.5, 0.8, 1), DimPairScore.CommonShare(0.5, 0.8, -1),
                DimPairScore.DuplicatesShare(FaceDuplicatesTests.At(0, 1000), FaceDuplicatesTests.At(distance, distance + 1000))];
            Assert.All(coefficients, coefficient => Assert.InRange(coefficient, -1, 1));
            Assert.InRange(line.Crowding, -1, 1);
        }
    }

    private static string[] Geometry(IEnumerable<DimLine> lines)
        => [.. lines.Select(line => $"{line.AlongMin:R}|{line.AlongMax:R}|{line.PerpOffset:R}|{line.ShiftNormal.X:R}|{line.ShiftNormal.Y:R}|{string.Join(',', line.OwnBoundaryElementIds.Select(id => id.Value).Order())}").Order()];
}
