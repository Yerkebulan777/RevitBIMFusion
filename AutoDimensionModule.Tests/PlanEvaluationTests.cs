using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanEvaluationTests
{
    [Fact]
    public void EvaluationUsesScoreOrderWithoutChangingChainIndices()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact high = Fact(1, 0, 0, 1000) with { Score = new DimLineScore(1, 0, double.PositiveInfinity) };
        ChainFact low = Fact(2, 100, 0, 1000) with { Score = new DimLineScore(-1, 0, double.PositiveInfinity) };
        var evaluation = new PlanEvaluation([Prepared(high, [0]), Prepared(low, [100])], preparation.Forecast) { CaptureLayout = true };

        PlanKey original = evaluation.EvaluatePlan([0, 1], [0, 0], true);
        var reordered = new PlanEvaluation([Prepared(low, [100]), Prepared(high, [0])], preparation.Forecast) { CaptureLayout = true };
        PlanKey expected = reordered.EvaluatePlan([0, 1], [0, 0], true);

        Assert.Equal(new[] { 2, 1 }, evaluation.LastLayout!.Value.TraceIds);
        Assert.Equal(expected, original);
    }
    [Fact]
    public void EvaluationReordersWhenMovedLineScoreChanges()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact high = Fact(1, 0, 0, 1000) with { Score = new DimLineScore(1, 0, double.PositiveInfinity) };
        ChainFact low = Fact(2, 10000, 0, 1000) with { Score = new DimLineScore(0, 0, double.PositiveInfinity) };
        var first = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { TraceId = 1, Score = high.Score };
        var second = first with { TraceId = 2, PerpOffset = UnitManager.MmToFoot(10000), Score = low.Score };
        var evaluation = new PlanEvaluation([
            Prepared(high, [0, 5000]) with { Source = first, Rescore = line => line with { Score = new DimLineScore(line.PerpOffset > 0 ? -1 : 1, 0, double.PositiveInfinity) } },
            Prepared(low, [10000]) with { Source = second, Rescore = line => line },
        ], preparation.Forecast) { CaptureLayout = true };

        evaluation.EvaluatePlan([0, 1], [0, 0], true);
        Assert.Equal(new[] { 2, 1 }, evaluation.LastLayout!.Value.TraceIds);
        evaluation.EvaluatePlan([0, 1], [1, 0], true);
        Assert.Equal(new[] { 1, 2 }, evaluation.LastLayout!.Value.TraceIds);
    }
    [Fact]
    public void MovingNeighborUpdatesStationaryLineScoreAndOrder()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var score = new DimLineScore(0, 0, double.PositiveInfinity);
        ChainFact moving = Fact(1, 3000, 0, 1000) with { Score = score };
        ChainFact stationary = Fact(2, 0, 0, 1000) with { Score = score };
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { TraceId = 2, Score = score };
        var neighbour = line with { TraceId = 1, PerpOffset = UnitManager.MmToFoot(3000) };
        var evaluation = new PlanEvaluation([
            Prepared(moving, [3000, 300]) with { Source = neighbour, Rescore = source => source },
            Prepared(stationary, [0]) with { Source = line, Rescore = source => source },
        ], preparation.Forecast) { CaptureLayout = true };

        evaluation.EvaluatePlan([0, 1], [0, 0], true);
        Assert.Equal(new[] { 1, 2 }, evaluation.LastLayout!.Value.TraceIds);
        evaluation.EvaluatePlan([0, 1], [1, 0], true);
        Assert.Equal(new[] { 2, 1 }, evaluation.LastLayout!.Value.TraceIds);
    }
    [Fact]
    public void CachedViewRestoresItsOwnCapturedLayout()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 0, 1000), [0, 5000])], preparation.Forecast) { CaptureLayout = true };
        evaluation.EvaluatePlan([0], [0], true);
        var first = evaluation.LastLayout!.Value;
        evaluation.EvaluatePlan([0], [1], true);
        Assert.NotEqual(first.Labels[0].Origin, evaluation.LastLayout!.Value.Labels[0].Origin);
        evaluation.EvaluatePlan([0], [0], true);
        Assert.Equal(first.Labels[0].Origin, evaluation.LastLayout!.Value.Labels[0].Origin);
    }
    [Fact]
    public void MovingAnotherChainReusesUnchangedLabelCandidates()
    {
        int roomChecks = 0;
        bool InRoom(LabelPoint point) { roomChecks++; return true; }
        List<LayoutLabel> Prepare(ChainFact fact, LabelMetrics metrics, LabelPoint normal)
        {
            double y = fact.PerpMm / 10000;
            return [new LayoutLabel(0, 0, 0, 1, new LabelPoint(0, y), new LabelPoint(0, y),
                new LabelPoint(1, 0), new LabelPoint(0, 1), 0.4, 0.1) { StaysInRoom = fact.TraceId == 1 ? InRoom : LayoutLabel.AnyPoint }];
        }

        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 0, 1000), [0]), Prepared(Fact(2, 100, 0, 1000), [100, 200])], Prepare);
        evaluation.EvaluatePlan([0, 1], [0, 0], true);
        int firstChecks = roomChecks;
        evaluation.EvaluatePlan([0, 1], [0, 1], true);

        Assert.True(firstChecks > 10);
        Assert.True(roomChecks - firstChecks < firstChecks / 2);
    }

    [Theory]
    [InlineData(400, 800, false)]
    [InlineData(400, 1000, true)]
    [InlineData(400, 1600, true)]
    [InlineData(800, 600, false)]
    public void JointAxisDepthUsesEverySelectedNeighborPosition(double firstAxis, double secondAxis, bool allowed)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation(DepthChains(firstAxis, secondAxis), preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], false);

        PlanKey joint = evaluation.EvaluatePlan([0, 1], [1, 1], false);

        Assert.Equal(allowed, joint.PreservesBaseline(baseline));
        Assert.Equal(allowed, evaluation.ScreenPlan([0, 1], [1, 1]).Key.PreservesBaseline(baseline));
        if (firstAxis == 400)
        {
            Assert.True(evaluation.EvaluatePlan([0, 1], [1, 0], false).PreservesBaseline(baseline));
            Assert.True(evaluation.EvaluatePlan([0, 1], [0, 1], false).PreservesBaseline(baseline));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AxisSearchRejectsAnOtherwiseBetterJointMoveWithInsufficientDepth(bool screen)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] prepared = DepthChains(400, 800);
        var evaluation = new PlanEvaluation(prepared, preparation.Forecast);
        PlanChain[] chains = [new(1, [0, 400], 200) { Score = 2 }, new(2, [1200, 800], 200) { Score = 1 }];

        PlanResult result = PlanSearch.FindBestAxisPositions(chains, [(0, 1)],
            choice => evaluation.EvaluatePlan([0, 1], choice, true),
            choice => screen ? evaluation.ScreenPlan([0, 1], choice) : default, 50);

        Assert.Equal([0, 1], result.Choice);
        Assert.Equal(2, result.Key.C);
        Assert.True(result.Key.PreservesBaseline(result.Baseline));
    }

    [Fact]
    public void AxisMoveAlsoPreservesDepthForTheStationaryNeighbor()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation(DepthChains(800, 800), preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], false);

        Assert.False(evaluation.EvaluatePlan([0, 1], [1, 0], false).PreservesBaseline(baseline));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(40, false)]
    public void FinalCollinearMergePreservesDepthAgainstTheSelectedPlan(double mergedAxisMm, bool allowed)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain PrepareSource(DimLine line, params double[] along)
        {
            double axis = UnitManager.FootToMm(line.PerpOffset * line.ShiftNormal.Y);
            return Prepared(Fact(line.TraceId, axis, along), [axis]) with
            {
                Source = line,
                RowPitchMm = 200,
                Sign = line.ShiftNormal.Y,
                Normal = new LabelPoint(0, line.ShiftNormal.Y),
            };
        }
        DimLine first = MergeAxisScoreTests.Line(1, 0, length: 1500);
        var second = first with { TraceId = 2, AlongMin = first.AlongMax, AlongMax = UnitManager.MmToFoot(3000), PerpOffset = UnitManager.MmToFoot(40) };
        var neighbor = first with { TraceId = 3, ShiftNormal = XYZ.BasisY.Negate(), AlongMax = second.AlongMax, PerpOffset = UnitManager.MmToFoot(-630) };
        PlanEvaluation.Chain[] baseline = [PrepareSource(first, 0, 1000, 1500), PrepareSource(second, 1500, 2000, 3000), PrepareSource(neighbor, 0, 2300, 3000)];
        MergeFrame frame = MergeFrame.Create(first, second);
        var axis = frame.CreateSpanAtOffset(UnitManager.MmToFoot(mergedAxisMm));
        DimLine merged = Assert.IsType<DimLine>(RoomLineMerger.BuildFinalCollinearLine(first, second, axis, [])) with { TraceId = 4 };
        PlanEvaluation.Chain[] selected = [PrepareSource(merged, 0, 1000, 1500, 2000, 3000), baseline[2]];
        var evaluation = new PlanEvaluation(selected, preparation.Forecast, baseline);
        PlanKey before = new PlanEvaluation(baseline, preparation.Forecast).EvaluatePlan([0, 1, 2], [0, 0, 0], false);

        PlanKey final = evaluation.EvaluatePlan([0, 1], [0, 0], false);

        Assert.Equal(603, PlanWallAxes.MeasureShiftDepthMm(neighbor, [], [first, second, neighbor]));
        Assert.Equal(allowed, final.PreservesBaseline(before));
    }

    [Theory]
    [InlineData(-100, true)]
    [InlineData(50, false)]
    public void ExistingStationaryDepthDeficitCanImproveButCannotGrow(double target, bool allowed)
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] chains = DepthChains(target, 800);
        chains[1] = chains[1] with
        {
            Fact = chains[1].Fact with { PerpMm = 400, Witnesses = [.. chains[1].Fact.Witnesses.Select(w => w with { PerpMinMm = 400, PerpMaxMm = 400 })] },
            AxesMm = [400],
            Source = chains[1].Source! with { PerpOffset = UnitManager.MmToFoot(-400) },
        };
        var evaluation = new PlanEvaluation(chains, preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], false);

        Assert.Equal(allowed, evaluation.EvaluatePlan([0, 1], [1, 0], false).PreservesBaseline(baseline));
    }

    [Fact]
    public void PlacementRechecksCurrentNeighborBeforeEachMove()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] chains = DepthChains(750, 1200);
        chains[0] = chains[0] with { AxesMm = [0, 750, 1000] };
        chains[1] = chains[1] with { Fact = chains[1].Fact with { PerpMm = 1500 }, AxesMm = [1500], Source = chains[1].Source! with { PerpOffset = UnitManager.MmToFoot(-1500) } };
        var evaluation = new PlanEvaluation(chains, preparation.Forecast);
        int[] current = [0, 0];
        Assert.True(evaluation.HasMoveClearance(current, [1, 0], []));
        current[0] = 1;
        Assert.False(evaluation.HasMoveClearance(current, [2, 0], []));
    }
    private static PlanEvaluation.Chain[] DepthChains(double firstAxis, double secondAxis)
    {
        ChainFact first = Fact(1, 0, 0, 1000, 3000);
        ChainFact second = Fact(2, 1200, 0, 2000, 3000);
        first = first with { Witnesses = [.. first.Witnesses.Select(witness => witness with { PerpMinMm = 0, PerpMaxMm = 0 })] };
        second = second with { Witnesses = [.. second.Witnesses.Select(witness => witness with { PerpMinMm = 1200, PerpMaxMm = 1200 })] };
        PlanEvaluation.Chain PrepareDepthChain(ChainFact fact, double target, double sign)
        {
            double y = UnitManager.MmToFoot(fact.PerpMm);
            var band = new LabelQuad(new LabelPoint(5, y), new LabelPoint(1, 0), 100, UnitManager.MmToFoot(100));
            var obstacles = new LabelObstacles([new LabelObstacle(band, "baseline band")]);
            var source = new DimLine(XYZ.BasisX, new XYZ(0, sign, 0), 0,
                UnitManager.MmToFoot(3000), sign * y, []) { TraceId = fact.TraceId };
            return Prepared(fact, [fact.PerpMm, target], obstacles) with
            {
                Source = source,
                RowPitchMm = 200,
                Sign = sign,
                Normal = new LabelPoint(0, sign),
            };
        }
        return [PrepareDepthChain(first, firstAxis, 1), PrepareDepthChain(second, secondAxis, -1)];
    }

    [Fact]
    public void ExistingDuplicateAllowsOtherMovesButRejectsNewDuplicate()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact first = Fact(1, 0, 0, 1000);
        ChainFact second = Fact(2, 100, 0, 1000);
        ChainFact third = Fact(3, 5000, 0, 1000) with
        {
            Witnesses = [new WitnessFact(0, -100, 100, 20, WitnessHost.Other) { Weight = BoundaryWeight.Auxiliary }, new WitnessFact(1000, -100, 100, 21, WitnessHost.Other) { Weight = BoundaryWeight.Auxiliary }],
        };
        ChainFact fourth = Fact(4, 10000, 3000, 4000);
        var evaluation = new PlanEvaluation([Prepared(first, [0]), Prepared(second, [100]),
            Prepared(third, [5000, 200, 5200]), Prepared(fourth, [10000, 11000])], preparation.Forecast);
        int[] group = [0, 1, 2, 3];
        PlanKey baseline = evaluation.EvaluatePlan(group, [0, 0, 0, 0], false);
        PlanKey unrelated = evaluation.EvaluatePlan(group, [0, 0, 0, 1], false);
        PlanKey newDuplicate = evaluation.EvaluatePlan(group, [0, 0, 1, 0], false);

        Assert.Equal(-1, baseline.D);
        Assert.True(unrelated.PreservesBaseline(baseline));
        Assert.False(newDuplicate.PreservesBaseline(baseline));
        Assert.True(newDuplicate.HasNewDuplicates);
        Assert.True(evaluation.ScreenPlan(group, [0, 0, 1, 0]).Key.HasNewDuplicates);
    }

    [Fact]
    public void DuplicateComparisonRejectsReplacingOldSegmentWithAnother()
    {
        ChainFact first = Fact(1, 0, 0, 1000);
        ChainFact second = Fact(2, 100, 0, 1000);
        ChainFact other = Fact(3, 100, 2000, 3000);
        ChainFact otherCopy = Fact(4, 200, 2000, 3000);
        Assert.False(FaceDuplicates.HasNewSegments([first, second], [first, second]));
        Assert.True(FaceDuplicates.HasNewSegments([first, second], [other, otherCopy]));
        Assert.True(FaceDuplicates.HasNewSegments([first, second], [first, second with { TraceId = 5 }]));
        Assert.True(FaceDuplicates.HasNewSegments([first, second], [first, second, first]));
    }
    [Fact]
    public void MergedLineKeepsExistingDuplicateButCannotInheritAnotherLinesDuplicate()
    {
        var ids = new TraceIds();
        int first = ids.Allocate(), second = ids.Allocate(), unrelated = ids.Allocate();
        int intermediate = ids.Allocate(first, unrelated);
        int merged = ids.Allocate(intermediate, ids.Allocate());
        ChainFact a = Fact(first, 0, 0, 1000);
        ChainFact b = Fact(second, 100, 0, 1000);
        ChainFact mergedA = a with { TraceId = merged };
        Assert.False(FaceDuplicates.HasNewSegments([a, b], [mergedA, b], ids));
        Assert.False(PlanVerification.VerifyMeasurements([a, b], [mergedA, b], 0, ids).HasNewDuplicates);
        var evaluation = new PlanEvaluation([Prepared(mergedA, [0]), Prepared(b, [100])], (_, _, _) => [],
            [Prepared(a, [0]), Prepared(b, [100])], ids);
        Assert.False(evaluation.EvaluatePlan([0, 1], [0, 0], false).HasNewDuplicates);
        int unrelatedMerge = ids.Allocate(unrelated, ids.Allocate());
        Assert.True(FaceDuplicates.HasNewSegments([a, b], [a with { TraceId = unrelatedMerge }, b], ids));
        Assert.True(FaceDuplicates.HasNewSegments([a, b], [mergedA, b, b with { TraceId = ids.Allocate() }], ids));
    }
    [Fact]
    public void DuplicateMatchingReassignsAmbiguousAncestorsWithoutLosingOldSegments()
    {
        var ids = new TraceIds();
        int first = ids.Allocate(), second = ids.Allocate(), other = ids.Allocate();
        int merged = ids.Allocate(first, other);
        var a = new FaceDuplicates.Duplicate(true, first, second, "a", "b");
        var b = a with { Left = other };
        var ambiguous = a with { Left = merged };
        Assert.False(FaceDuplicates.HasNewSegments([a, b], [ambiguous, a], ids));
        Assert.True(FaceDuplicates.HasNewSegments([a], [ambiguous, a], ids));
    }
    private static readonly LabelMetrics Glyph = LabelLayoutConfig.CreateMetrics(0.01, 1);
    private static ChainFact Fact(int id, double perp, params double[] along) => new(id, false, 1, 0, perp, [.. along.Select(value => new WitnessFact(value, -100, 100, (long)value + 1, WitnessHost.Crossing) { Weight = BoundaryWeight.Auxiliary })], [], 3000, "", 0, TraceId: id);
    private static PlanEvaluation.Chain Prepared(ChainFact fact, double[] axes, LabelObstacles? obstacles = null)
    {
        obstacles ??= new LabelObstacles([]);
        var index = new PlanXyIndex(5);
        for (int i = 0; i < obstacles.Frames.Count; i++)
        {
            index.Add(i, obstacles.Frames[i].Bounds);
        }
        return new PlanEvaluation.Chain(fact, Glyph, new LabelPoint(0, 1), 100, 1, axes, obstacles, index);
    }

    [Fact]
    public void AxisMovementPreservesFixedReferencesAndEveryR0Pair()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 1000, 2000), [0, 5000]), Prepared(Fact(2, 100, 0, 1000, 2000, 4000), [100])], preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], false);
        Assert.Equal(4, evaluation.LastLabels);
        Assert.Equal(evaluation.R0.Count, baseline.H);
        Assert.Empty(evaluation.FindLostMeasures([0, 0]));
        PlanKey moved = evaluation.EvaluatePlan([0, 1], [1, 0], false);
        Assert.Equal(4, evaluation.LastLabels);
        Assert.Equal(baseline.H, moved.H);
        Assert.Empty(evaluation.FindLostMeasures([1, 0]));
        var losing = new PlanEvaluation([Prepared(Fact(1, 5000, 1100, 2100), [5000, 0]), Prepared(Fact(2, 100, 0, 1000, 1500, 2000, 4000), [100])], preparation.Forecast);
        PlanKey original = losing.EvaluatePlan([0, 1], [0, 0], false);
        PlanKey changed = losing.EvaluatePlan([0, 1], [1, 0], false);
        Assert.Equal(original.H, changed.H);
        Assert.Empty(losing.FindLostMeasures([1, 0]));
        Assert.True(changed.PreservesBaseline(original));
    }

    [Fact]
    public void FullEvaluationCombinesCoverageConflictsAndDeterministicLedgerOrder()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact first = Fact(1, 0, 0, 1);
        ChainFact second = Fact(2, 10000, 0, 1000);
        var obstacle = new LabelQuad(new LabelPoint(UnitManager.MmToFoot(500), 0), new LabelPoint(1, 0), 10, 10);
        var evaluation = new PlanEvaluation([Prepared(first, [0], new LabelObstacles([new LabelObstacle(obstacle, "body")])), Prepared(second, [10000])], preparation.Forecast);
        PlanKey result = evaluation.EvaluatePlan([1, 0], [0, 0], true);
        Assert.Equal(evaluation.R0.Count, result.H);
        Assert.True(result.C > 0);
        Assert.True(result.U > 0);
        Assert.Equal(["#1@0", "#2@500"], evaluation.LastConflicts.Names);
        ConflictReport previous = evaluation.LastConflicts;
        PlanKey repeated = evaluation.EvaluatePlan([0, 1], [0, 0], true);
        Assert.Equal(result, repeated);
        Assert.Equal(previous.Names, evaluation.LastConflicts.Names);
        Assert.Equal([0, 1], evaluation.LastConflicts.Inputs.Select(label => label.ChainId));
        Assert.Equal([0, 1], evaluation.LastConflicts.Inputs.Select(label => label.Id));
    }

    [Fact]
    public void LabelCacheReusesFixedReferencesWhenAnotherChainMoves()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var calls = new List<(int Trace, int Witnesses)>();
        List<LayoutLabel> PrepareLabels(ChainFact fact, LabelMetrics metrics, LabelPoint normal)
        {
            calls.Add((fact.TraceId, fact.Witnesses.Count));
            return preparation.Forecast(fact, metrics, normal);
        }
        ChainFact dense = Fact(1, -500, 0, 1000, 2000, 4000) with { Labels = [new LabelFact(10000, 250, false)] };
        ChainFact sparse = Fact(2, 500, -500, 1000, 2000, 4500) with { Labels = [new LabelFact(10, 250, false)] };
        var evaluation = new PlanEvaluation([Prepared(dense, [-500]), Prepared(sparse, [500, 5000])], PrepareLabels);
        evaluation.EvaluatePlan([0, 1], [0, 0], false);
        int baselineLabels = evaluation.LastLabels;
        evaluation.EvaluatePlan([0, 1], [0, 1], false);
        Assert.Equal(baselineLabels, evaluation.LastLabels);
        Assert.Equal(0, calls.Count(call => call == (1, 2)));
        Assert.Equal(1, calls.Count(call => call == (1, 4)));
        int count = calls.Count;
        evaluation.EvaluatePlan([0, 1], [0, 0], false);
        Assert.Equal(count, calls.Count);
    }


    [Theory]
    [InlineData(0)]
    [InlineData(0.73)]
    public void IndexedObstacleCountMatchesFullScan(double angle)
    {
        var random = new Random(819);
        LabelQuad[] frames = [.. Enumerable.Range(0, 80).Select(_ => new LabelQuad(
            new LabelPoint(random.NextDouble() * 8 - 4, random.NextDouble() * 8 - 4),
            new LabelPoint(Math.Cos(angle), Math.Sin(angle)), 0.8, 0.4)),
            new LabelQuad(new LabelPoint(0, 0), new LabelPoint(1, 0), 1000, 1000)];
        var obstacles = new LabelObstacles([.. frames.Select(frame => new LabelObstacle(frame, "body"))]);
        var label = new LayoutLabel(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0),
            new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 0, 1000), [0], obstacles)], (_, _, _) => [label]);

        PlanKey result = evaluation.EvaluatePlan([0], [0], false);

        LabelCandidate candidate = Assert.Single(evaluation.LastConflicts.Final);
        Assert.Equal(LabelGeometry.CountObstacleHits(candidate.Frame, frames), result.C);
    }


    [Fact]
    public void AxisSearchNeverChangesTheRetainedReferences()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact low = Fact(1, 0, 1000, 2000) with { Score = new DimLineScore(0, 0.2, double.MaxValue) };
        ChainFact high = Fact(2, 100, 0, 1000, 2000, 4000) with { Score = new DimLineScore(0, 0.8, double.MaxValue) };
        var evaluation = new PlanEvaluation([Prepared(low, [0, 5000]), Prepared(high, [100])], preparation.Forecast);

        evaluation.EvaluatePlan([0, 1], [0, 0], false);
        Assert.Equal(4, evaluation.LastLabels);
        evaluation.EvaluatePlan([0, 1], [1, 0], false);
        Assert.Equal(4, evaluation.LastLabels);
    }

    [Fact]
    public void PartialGroupEvaluationIncludesEveryOtherChainAndItsConflicts()
    {
        var label = new LayoutLabel(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0),
            new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
        var evaluation = new PlanEvaluation(
            [Prepared(Fact(1, 0, 0, 1000), [0]), Prepared(Fact(2, 5000, 0, 1000), [5000])], (_, _, _) => [label]);
        PlanKey full = evaluation.EvaluatePlan([0, 1], [0, 0], false);
        PlanKey partial = evaluation.EvaluatePlan([0], [0], false);
        Assert.True(full.C > 0);
        Assert.Equal(full, partial);
        Assert.Equal(2, evaluation.LastLabels);
    }

    [Fact]
    public void MovementCountsNewDuplicateSegmentsWithoutChangingFixedReferences()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation(
            [Prepared(Fact(1, 0, 0, 1000), [0]), Prepared(Fact(2, 5000, 0, 1000), [5000, 100])], preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], false);
        PlanKey moved = evaluation.EvaluatePlan([1], [1], false);
        Assert.Equal(1, baseline.D);
        Assert.Equal(-1, moved.D);
        Assert.Equal(baseline.H, moved.H);
        Assert.Empty(evaluation.FindLostMeasures([0, 1]));
    }

    [Fact]
    public void ExactScreenDoesNotPrepareOrLayOutLabels()
    {
        int preparations = 0;
        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 0, 1000), [0, 100])], (_, _, _) =>
        {
            preparations++;
            return [];
        });
        PlanScreen screen = evaluation.ScreenPlan([0], [1]);
        Assert.True(screen.ExactGeometry);
        Assert.Equal(0, preparations);
        Assert.Equal(evaluation.R0.Count, screen.Key.H);
        Assert.Equal(1, screen.Key.D);
    }

    [Fact]
    public void ExactScreenIncludesCrossingsWithDistantObliqueChains()
    {
        ChainFact oblique = new(2, false, Math.Sqrt(0.5), Math.Sqrt(0.5), -5000,
            [.. new[] { -2000, 3000, 8000 }.Select(along => new WitnessFact(along, 5000, 5000, along + 10000, WitnessHost.Crossing))],
            [], 3000, "", 0, TraceId: 2);
        PlanEvaluation.Chain[] chains = [Prepared(Fact(1, 0, 0, 10000), [0, 1000]), Prepared(oblique, [-5000])];
        var evaluation = new PlanEvaluation(chains, (_, _, _) => []);
        PlanScreen screen = evaluation.ScreenPlan([0], [1]);
        ChainFact[] moved = [chains[0].GetFactAtAxis(1), chains[1].GetFactAtAxis(0)];
        PlanVerification.Measurements reference = PlanVerification.VerifyMeasurements(evaluation.R0Chains, moved, 0);
        Assert.True(reference.X > 0);
        Assert.Equal(reference.X, screen.Key.X);
        Assert.Equal(reference.D, screen.Key.D);
        Assert.Equal(evaluation.R0.Count - reference.ExactLost.Length, screen.Key.H);
    }

    [Fact]
    public void CachedGlobalEvaluationMatchesFreshFullViewEvaluationAcrossAxisChanges()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] chains =
        [
            Prepared(Fact(1, 0, 0, 500, 1000), [0, 500]),
            Prepared(Fact(2, 4000, 0, 500, 1000), [4000, 1000]),
            Prepared(Fact(3, 8000, 2000, 3000), [8000, 8500]),
        ];
        var cached = new PlanEvaluation(chains, preparation.Forecast);
        int[][] choices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 0, 1], [1, 1, 1], [0, 0, 0]];
        foreach (int[] choice in choices)
        {
            cached.Current[0] = choice[0];
            cached.Current[1] = choice[1];
            var fresh = new PlanEvaluation(chains, preparation.Forecast);
            PlanKey reference = fresh.EvaluatePlan([0, 1, 2], choice, true);
            PlanKey actual = cached.EvaluatePlan([2], [choice[2]], true);
            Assert.Equal(reference, actual);
            Assert.Equal(fresh.LastConflicts.Pairs, cached.LastConflicts.Pairs);
            PlanScreen screen = cached.ScreenPlan([2], [choice[2]]);
            Assert.Equal(reference.X, screen.Key.X);
            Assert.Equal(reference.H, screen.Key.H);
            Assert.Equal(reference.D, screen.Key.D);
        }
    }

    [Fact]
    public void CompleteViewCacheReusesAcrossPiecesAndRestoresDiagnostics()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] chains = [Prepared(Fact(1, 0, 0, 500, 1000), [0, 500]), Prepared(Fact(2, 5000, 0, 1000), [5000])];
        var evaluation = new PlanEvaluation(chains, preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], true);
        ConflictReport original = evaluation.LastConflicts;
        string[] blocked = evaluation.LastBlocked;
        var pairs = evaluation.LastBlockedPairs;
        PlanFocus focus = evaluation.LastFocus;
        int labels = evaluation.LastLabels;
        evaluation.EvaluatePlan([0], [1], true);
        PlanKey reused = evaluation.EvaluatePlan([1], [0], true);
        Assert.Same(focus, evaluation.LastFocus);
        Assert.Equal(2, evaluation.LayoutEvaluations);
        Assert.Equal(1, evaluation.LayoutCacheHits);
        Assert.Equal(baseline, reused);
        Assert.Same(original, evaluation.LastConflicts);
        Assert.Same(blocked, evaluation.LastBlocked);
        Assert.Same(pairs, evaluation.LastBlockedPairs);
        Assert.Equal(labels, evaluation.LastLabels);
    }

    [Fact]
    public void CompleteViewCacheInvalidatesWhenAnOutsidePieceAxisChanges()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        PlanEvaluation.Chain[] chains = [Prepared(Fact(1, 0, 0, 1000), [0]), Prepared(Fact(2, 5000, 0, 1000), [5000, 100])];
        var evaluation = new PlanEvaluation(chains, preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0], [0], true);
        evaluation.Current[1] = 1;
        PlanKey changed = evaluation.EvaluatePlan([0], [0], true);
        var reference = new PlanEvaluation(chains, preparation.Forecast);
        Assert.Equal(reference.EvaluatePlan([0, 1], [0, 1], true), changed);
        Assert.Equal(1, baseline.D);
        Assert.Equal(-1, changed.D);
        Assert.Equal(2, evaluation.LayoutEvaluations);
    }

    [Fact]
    public void UnresolvedAbortKeepsTheFullEvaluationWinner()
    {
        var wall = new LabelObstacles([new LabelObstacle(LabelQuad.FromBox(new XyBox(-10, -10, 10, 10)), "wall")]);
        double farY = UnitManager.MmToFoot(4000);
        var farWall = new LabelObstacles([new LabelObstacle(LabelQuad.FromBox(new XyBox(UnitManager.MmToFoot(500), farY - 10, UnitManager.MmToFoot(500) + 20, farY + 10)), "far")]);
        PlanEvaluation.Chain[] prepared =
        [
            Prepared(Fact(1, 0, 0, 1000), [0, 10000], wall),
            Prepared(Fact(2, 0, 0, 1000), [0, 4000], farWall),
        ];
        List<LayoutLabel> PrepareLabels(ChainFact fact, LabelMetrics _, LabelPoint __)
        {
            double x = UnitManager.MmToFoot(500) + ((fact.TraceId - 1) * 10);
            var point = new LabelPoint(x, UnitManager.MmToFoot(fact.PerpMm));
            return [new LayoutLabel(0, 0, 0, 0.7, point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1)];
        }

        PlanChain[] chains = [new(1, prepared[0].AxesMm, 100) { Score = 1 }, new(2, prepared[1].AxesMm, 100) { Score = 2 }];
        var limited = new PlanEvaluation(prepared, PrepareLabels);
        int truncatedBefore = limited.TruncatedLayouts;
        PlanResult aborted = PlanSearch.FindBestAxisPositions(chains, [],
            choice => limited.EvaluatePlan([0, 1], choice, true),
            _ => default, 100,
            (choice, limit) => limited.EvaluatePlan([0, 1], choice, true, abortUnresolved: limit));
        PlanResult full = PlanSearch.FindBestAxisPositions(chains, [],
            choice => new PlanEvaluation(prepared, PrepareLabels).EvaluatePlan([0, 1], choice, true),
            _ => default, 100);
        Assert.True(limited.TruncatedLayouts > truncatedBefore, "the limited search must truncate at least one layout");
        Assert.True(full.Key.U < full.Baseline.U, $"the full search must find a better plan; baseline={full.Baseline}, winner={full.Key}");
        Assert.Equal(0, aborted.Key.U);
        Assert.Equal(full.Baseline, aborted.Baseline);
        Assert.Equal(full.Choice, aborted.Choice);
        Assert.Equal(full.Key, aborted.Key);
    }

    [Fact]
    public void FocusSolvesObstacleProblemWithOwnLineAndFewerStatesThanFullEnumeration()
    {
        var wall = new LabelObstacles([new LabelObstacle(LabelQuad.FromBox(new XyBox(-10, -10, 10, 10)), "wall")]);
        PlanEvaluation.Chain[] prepared =
        [
            Prepared(Fact(1, 0, 0, 1000), [0, 10000], wall),
            Prepared(Fact(2, 200000, 0, 1000), [200000, 200250, 200500, 200750, 201000]),
            Prepared(Fact(3, 400000, 0, 1000), [400000, 400250, 400500, 400750, 401000]),
        ];
        List<LayoutLabel> PrepareLabels(ChainFact fact, LabelMetrics _, LabelPoint __)
        {
            var point = new LabelPoint(UnitManager.MmToFoot(500), UnitManager.MmToFoot(fact.PerpMm));
            return [new LayoutLabel(0, 0, 0, 0.7, point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1)];
        }

        PlanChain[] chains = [.. prepared.Select((chain, i) => new PlanChain(i + 1, chain.AxesMm, 100) { Score = i })];
        int[] all = [0, 1, 2];
        var evaluation = new PlanEvaluation(prepared, PrepareLabels);
        PlanResult focused = PlanSearch.FindBestAxisPositions(chains, [],
            choice => evaluation.EvaluatePlan(all, choice, true), _ => default, 100,
            focus: choice => evaluation.FindFocus(all, choice));
        PlanFocus first = new PlanEvaluation(prepared, PrepareLabels).FindFocus(all, [0, 0, 0]);
        PlanResult exhaustive = PlanSearch.FindBestAxisPositions(chains, [],
            choice => new PlanEvaluation(prepared, PrepareLabels).EvaluatePlan(all, choice, true), _ => default, 100);
        Assert.Equal([0], first.Chains);
        Assert.Empty(first.Collisions);
        Assert.Equal([1, 0, 0], focused.Choice);
        Assert.Equal(exhaustive.Key, focused.Key);
        Assert.True(focused.Simulations < exhaustive.Simulations, $"{focused.Simulations} vs {exhaustive.Simulations}");
    }

    [Fact]
    public void LayoutAbortKeepsTheProvenUnresolvedLowerBound()
    {
        var wall = new LabelObstacles([new LabelObstacle(LabelQuad.FromBox(new XyBox(-10, -10, 10, 10)), "wall")]);
        PlanEvaluation.Chain[] chains = [Prepared(Fact(1, 0, 0, 1000), [0, 100], wall)];
        List<LayoutLabel> PrepareLabels(ChainFact _, LabelMetrics __, LabelPoint ___)
        {
            var point = new LabelPoint(UnitManager.MmToFoot(500), 0);
            return [new LayoutLabel(0, 0, 0, 0.7, point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1)];
        }

        var evaluation = new PlanEvaluation(chains, PrepareLabels);
        PlanKey full = evaluation.EvaluatePlan([0], [0], true);
        int labels = evaluation.LastLabels;
        ConflictReport conflicts = evaluation.LastConflicts;
        string[] blocked = evaluation.LastBlocked;
        var pairs = evaluation.LastBlockedPairs;
        PlanKey aborted = evaluation.EvaluatePlan([0], [1], true, abortUnresolved: 0);
        Assert.Equal(1, full.U);
        Assert.InRange(aborted.U, 1, full.U);
        Assert.Equal(1, evaluation.TruncatedLayouts);
        Assert.Equal(labels, evaluation.LastLabels);
        Assert.Same(conflicts, evaluation.LastConflicts);
        Assert.Same(blocked, evaluation.LastBlocked);
        Assert.Same(pairs, evaluation.LastBlockedPairs);
    }

    [Fact]
    public void ExactScreenAndGlobalCachesChooseTheSamePlanAsTheFullEvaluationSchedule()
    {
        var wall = new LabelObstacles([new LabelObstacle(new LabelQuad(new LabelPoint(0, 0), new LabelPoint(1, 0), 100, 1.2), "wall")]);
        PlanEvaluation.Chain[] prepared =
        [
            Prepared(Fact(1, 0, 0, 1000), [0, 1000, -1000, -500], wall),
            Prepared(Fact(2, 3000, 0, 1000), [3000]),
        ];
        List<LayoutLabel> PrepareLabels(ChainFact fact, LabelMetrics _, LabelPoint __)
        {
            var point = new LabelPoint(UnitManager.MmToFoot(500), UnitManager.MmToFoot(fact.PerpMm));
            return [new LayoutLabel(0, 0, 0, UnitManager.MmToFoot(1000), point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.5, 0.1)];
        }

        PlanChain[] chains = [new(1, prepared[0].AxesMm, 100) { Score = 1 }, new(2, prepared[1].AxesMm, 100) { Score = 2 }];
        var cached = new PlanEvaluation(prepared, PrepareLabels);
        PlanKey EvaluateAll(int[] choice)
        {
            var fresh = new PlanEvaluation(prepared, PrepareLabels);
            return fresh.EvaluatePlan([0, 1], choice, true);
        }

        PlanResult optimized = PlanSearch.FindBestAxisPositions(chains, [],
            choice => cached.EvaluatePlan([0, 1], choice, true),
            choice => cached.ScreenPlan([0, 1], choice), 100);
        PlanResult reference = PlanSearch.FindBestAxisPositions(chains, [], EvaluateAll, _ => default, 100);
        Assert.True(reference.Baseline.U > 0 || reference.Baseline.C > 0);
        Assert.Equal([3, 0], reference.Choice);
        Assert.Equal(reference.Choice, optimized.Choice);
        Assert.Equal(reference.Key, optimized.Key);
        Assert.Equal(reference.Baseline, optimized.Baseline);
        // Дубли исходного состояния не отсекают кандидатов: отсечение по D покрыто в PlanSearchTests.
        Assert.Equal(1, optimized.Key.D);
    }

}
