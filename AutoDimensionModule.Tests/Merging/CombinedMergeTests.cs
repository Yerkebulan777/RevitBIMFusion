using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CombinedMergeTests
{
    [Theory]
    [InlineData(1000, 100, 2)]
    [InlineData(1000, 0, 1)]
    [InlineData(1500, 100, 2)]
    [InlineData(1500, 0, 1)]
    [InlineData(1501, 100, 2)]
    [InlineData(1501, 0, 2)]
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
        // The collinear #1+#3 has the larger line + pair total; rescoring may reverse the log order.
        Assert.Matches(@"#1\+#3|#3\+#1", DimLineJournal.Lines.First(text => text.Contains("→")));
    }

    [Fact]
    public void StackedNeighbourBeatsEndToEndNeighbourByOverlap()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        DimLineJournal.Lines.Clear();
        var equalPacking = new DimensionReferenceCounter { PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset) < 1e-8 ? 1 : -1) };
        RoomLineMerger.MergeAcrossRooms([Line(1, 0, 4000), Line(2, 4000, 8000, 500), Line(3, 0, 4000, 500)], Context(equalPacking));
        string firstJoin = DimLineJournal.Lines.First(text => text.Contains("→"));
        // Full scores reorder the head/partner scan; the test pins the merged pair {1, 3}, not the row order.
        Assert.True(firstJoin.Contains("#1+#3") || firstJoin.Contains("#3+#1"), firstJoin);
    }

    [Fact]
    public void LineAndPairMinimumsAreIndependent()
    {
        using var pairMin = new PairMinScoreScope();
        var line = new DimLineScore(1, 1, CoefficientContractTests.NeutralStepMm, CollisionCount: 0) { MeanDensity = 0.5 };
        var pair = new DimPairScore(1, 1) { Collinearity = 1 };
        DimensionThresholds.MergeLineMinScore = 0.3;
        DimensionThresholds.MergePairMinScore = 0.3;
        Assert.Null(MergeScoreGate.Evaluate(line, pair));
        DimensionThresholds.MergeLineMinScore = 0.2;
        Assert.Null(MergeScoreGate.Evaluate(line, pair)?.Text);
        DimensionThresholds.MergePairMinScore = 0.5;
        Assert.StartsWith("pair-score 0.33<0.5", MergeScoreGate.Evaluate(line, pair)?.Text);
    }


    [Fact]
    public void MergeScoresAllCoefficientsAndFinalLinesAreRescored()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100);
        var references = new DimensionReferenceCounter
        {
            PackingResult = line => MergeAxisScoreTests.F(line, 1),
        };
        DimLine perpendicular = new(new XYZ(0, 1, 0), new XYZ(-1, 0, 0), UnitManager.MmToFoot(300), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(-1000), [])
        {
            TraceId = 4,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(4)],
        };

        // Crowding is measured during the merge now, so the pair merges with the full score of the chosen axis.
        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, 1000), Line(2, 1000, 2000), perpendicular], Context(references));
        Assert.Equal(2, result.Count);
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

    [Fact]
    public void TieBreakPrefersHigherScoringParentAndItsAxisOverLowerPerpOffset()
    {
        var score = new DimLineScore(1, 1, 0);
        var pair = new DimPairScore(1, 1);
        DimLine lowOffset = Line(1, 0, 1000, offsetMm: 0) with { Score = score };
        DimLine highOffset = Line(2, 0, 1000, offsetMm: 1000) with { Score = score };

        var worseAxis = new RoomLineMerger.JoinOption(0, 1, 1, 2, lowOffset, "merge", pair, BestParentScore: 5.0, BestParentAxisDistance: 1000);
        var betterAxis = new RoomLineMerger.JoinOption(0, 1, 1, 2, highOffset, "merge", pair, BestParentScore: 5.0, BestParentAxisDistance: 0);
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([worseAxis, betterAxis]));
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([betterAxis, worseAxis]));

        var lowerParentPair = new RoomLineMerger.JoinOption(0, 1, 1, 2, lowOffset, "merge", pair, BestParentScore: 3.0, BestParentAxisDistance: 0);
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([lowerParentPair, betterAxis]));
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([betterAxis, lowerParentPair]));

        // Within DimLineScoreTieShare (0.005) of BestParentScore, staying on the better parent's axis (distance 0) beats being forced off it.
        var tiedHigherParentOffAxis = new RoomLineMerger.JoinOption(0, 1, 1, 2, lowOffset, "merge", pair, BestParentScore: 5.004, BestParentAxisDistance: 1000);
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([tiedHigherParentOffAxis, betterAxis]));
        Assert.Equal(betterAxis, RoomLineMerger.SelectBestMerge([betterAxis, tiedHigherParentOffAxis]));

        // When BestParentAxisDistance also ties within the BestParentScore tie band, higher BestParentScore wins.
        var tiedHigherParentOnAxis = new RoomLineMerger.JoinOption(0, 1, 1, 2, lowOffset, "merge", pair, BestParentScore: 5.004, BestParentAxisDistance: 0);
        Assert.Equal(tiedHigherParentOnAxis, RoomLineMerger.SelectBestMerge([tiedHigherParentOnAxis, betterAxis]));
        Assert.Equal(tiedHigherParentOnAxis, RoomLineMerger.SelectBestMerge([betterAxis, tiedHigherParentOnAxis]));
    }

    [Fact]
    public void MergeAcrossRoomsCountsCrossingsAndSelectsTheSameAxisInBothInputOrders()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Line 1 at x in [0, 1000], y=0 crosses a vertical line at x=500; Line 2 at x in [1000, 2000], y=500 does not cross it.
        // The opposing line covers 400 mm. The lower axis leaves 1200 mm there instead of 700 mm.
        DimLine crossingVertical = new(new XYZ(0, 1, 0), new XYZ(-1, 0, 0), UnitManager.MmToFoot(-500), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(-500), [])
        {
            TraceId = 3,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(3)],
        };
        // 400 mm long (below MergeFrontLineMinLengthMm) so it only steers the shift normal and is not a front-line obstacle.
        PlanWallAxes.Axis guardOwnWall = new(new XYZ(0, UnitManager.MmToFoot(5000), 0), XYZ.BasisX, UnitManager.MmToFoot(4000), 0, 4);
        DimLine aheadOpposing = new(new XYZ(1, 0, 0), new XYZ(0, -1, 0), 0, UnitManager.MmToFoot(400), UnitManager.MmToFoot(-1200), [])
        {
            TraceId = 4,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(4)],
        };
        DimLine lowerCrossing = Line(1, 0, 1000, offsetMm: 0) with { ReferenceFaces = [new FaceKey(1, 0, 0, 0)] };
        DimLine higherClean = Line(2, 1000, 2000, offsetMm: 500) with { ReferenceFaces = [new FaceKey(2, 0, 0, 0)] };
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [guardOwnWall], [], new TraceIds());

        List<DimLine> forward = RoomLineMerger.MergeAcrossRooms([lowerCrossing, higherClean, crossingVertical, aheadOpposing], context);
        List<DimLine> reverse = RoomLineMerger.MergeAcrossRooms([aheadOpposing, crossingVertical, higherClean, lowerCrossing], context);

        DimLine mergedForward = Assert.Single(forward, static line => line.OwnBoundaryElementIds.Any(id => id.Value == 1));
        DimLine mergedReverse = Assert.Single(reverse, static line => line.OwnBoundaryElementIds.Any(id => id.Value == 1));
        Assert.Equal(0, UnitManager.FootToWholeMm(mergedForward.PerpOffset));
        Assert.Equal(0, UnitManager.FootToWholeMm(mergedReverse.PerpOffset));
        Assert.Equal(1, mergedForward.Score!.Value.LineCrossings);
        Assert.Equal(1, mergedReverse.Score!.Value.LineCrossings);
    }

    [Fact]
    public void SufficientMidpointWinsRegardlessOfInputOrder()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Line 1 at y=0 has high initial face density (lower initial score); Line 2 at y=500 is unobstructed.
        // A sufficient midpoint total ends the search before the parent tie-break, in either order.
        DimLineMeasurement.Face[] denseFaces =
        [
            .. Enumerable.Range(0, 10).Select(i => new DimLineMeasurement.Face([new XYZ(UnitManager.MmToFoot(i * 100), 0, 0)], 100 + i, WitnessHost.Crossing)),
        ];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 1 && Math.Abs(UnitManager.FootToWholeMm(line.PerpOffset)) < 10 ? denseFaces : DimensionReferenceCounter.MergedEndFaces(line),
        }, [], [], new TraceIds());
        DimLine lower = Line(1, 0, 1000, offsetMm: 0);
        DimLine higher = Line(2, 1000, 2000, offsetMm: 500);

        DimLine forward = Assert.Single(RoomLineMerger.MergeAcrossRooms([lower, higher], context));
        DimLine reverse = Assert.Single(RoomLineMerger.MergeAcrossRooms([higher, lower], context));

        Assert.Equal(250, UnitManager.FootToWholeMm(forward.PerpOffset));
        Assert.Equal(250, UnitManager.FootToWholeMm(reverse.PerpOffset));
    }

    [Fact]
    public void OpposingShiftInCrossMergeStillMergesWithWorstCollisions()
    {
        using var pairMin = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        DimLineJournal.Lines.Clear();
        RoomRef room = new(new ElementId(100), 60);
        DimLine first = Line(1, 0, 1000, offsetMm: 0) with { Rooms = [room] };
        DimLine second = Line(2, 1000, 2000, offsetMm: 0) with { Rooms = [room], ShiftNormal = new XYZ(0, -1, 0) };

        var context = Context(new DimensionReferenceCounter { CollisionCount = 5 });
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([first, second], context);
        List<DimLine> exhaustive = RoomLineMerger.MergeAcrossRoomsExhaustively([first, second], context);

        Assert.Single(merged);
        Assert.Single(exhaustive);
    }

    [Fact]
    public void ZeroToleranceUsesLengthForAnExactFaceTie()
    {
        double saved = DimensionThresholds.DimLineScoreTieShare;
        try
        {
            DimensionThresholds.DimLineScoreTieShare = 0;
            DimensionFacePick longer = new(100, 1000, 0, 1);
            DimensionFacePick shorter = new(100, 800, 10, 2);
            Assert.Equal([0], DimensionFacePick.SelectUsableFaces([longer, shorter], 30));
            Assert.Equal([1], DimensionFacePick.SelectUsableFaces([shorter, longer], 30));
            Assert.Equal([0], DimensionFacePick.SelectUsableFaces([longer, shorter with { FaceLength = 1000 }], 30));
        }
        finally
        {
            DimensionThresholds.DimLineScoreTieShare = saved;
        }
    }

    [Fact]
    public void NewCrossingUpdatesScoreWithoutReorderingSurvivorsForDuplicateRemoval()
    {
        using var minimums = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine vertical = Line(30, -5500, 5500) with
        {
            Direction = new XYZ(0, 1, 0),
            ShiftNormal = new XYZ(-1, 0, 0),
            PerpOffset = UnitManager.MmToFoot(-1500),
        };
        DimLine distant = vertical with
        {
            TraceId = 40,
            PerpOffset = UnitManager.MmToFoot(-9000),
            AlongMax = UnitManager.MmToFoot(3500),
            OwnBoundaryElementIds = [new ElementId(40)],
        };
        DimLine[] lines = [Line(10, 0, 1000), Line(20, 2000, 3000), vertical, distant];
        List<DimLine> initial = Context().Score(lines);
        Assert.True(initial[2].Score!.Value.Total > initial[3].Score!.Value.Total);
        Assert.Equal(0, initial[2].Score!.Value.LineCrossings);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(lines, Context());
        DimLine[] survivors = [.. result.Where(line => line.TraceId is 30 or 40)];
        Assert.Equal([30, 40], survivors.Select(line => line.TraceId));
        Assert.Equal(1, survivors[0].Score!.Value.LineCrossings);
        Assert.True(survivors[0].Score!.Value.Total < survivors[1].Score!.Value.Total);
    }

    [Fact]
    public void OnlyFinalMergedGeometryNeedsTextRows()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        int packed = 0;
        var counter = new DimensionReferenceCounter
        {
            PackingResult = line =>
            {
                if (line.OwnBoundaryElementIds.Count > 1)
                {
                    packed++;
                }

                return new(1, 1);
            },
        };
        DimLine result = Assert.Single(RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, 1000), Line(2, 1000, 2000, 500)], Context(counter)));
        Assert.Equal(1, packed);
        Assert.Equal(1, result.Score!.Value.DensityRows);
    }

    private static DimLineContext Context(DimensionReferenceCounter? references = null) => new(new View(), references ?? new(), [], [], new TraceIds());

    private static DimLine Line(int id, double from, double to, double offsetMm = 0) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(from), UnitManager.MmToFoot(to), UnitManager.MmToFoot(offsetMm), [])
    {
        TraceId = id,
        Weight = BoundaryWeight.Brickwork,
        OwnBoundaryElementIds = [new ElementId(id)],
    };
}