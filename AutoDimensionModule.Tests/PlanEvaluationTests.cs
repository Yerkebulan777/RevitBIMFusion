using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanEvaluationTests
{
    private static readonly LabelMetrics Glyph = LabelLayoutConfig.CreateMetrics(0.01, 1);
    private static ChainFact Fact(int id, double perp, params double[] along) => new(id, false, 1, 0, perp, [.. along.Select(value => new WitnessFact(value, -100, 100, (long)value + 1, WitnessHost.Crossing))], [], 3000, "", 0, TraceId: id);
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
    public void OwnershipMovementChangesRetainedLabelsAndChecksEveryR0Pair()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        var evaluation = new PlanEvaluation([Prepared(Fact(1, 0, 1000, 2000), [0, 5000]), Prepared(Fact(2, 100, 0, 1000, 2000, 4000), [100])], preparation.Forecast);
        PlanKey baseline = evaluation.EvaluatePlan([0, 1], [0, 0], [], false);
        Assert.Equal(3, evaluation.LastLabels);
        Assert.Equal(evaluation.R0.Count, baseline.H);
        Assert.Empty(evaluation.FindLostMeasures([0, 0]));
        PlanKey moved = evaluation.EvaluatePlan([0, 1], [1, 0], [], false);
        Assert.Equal(4, evaluation.LastLabels);
        Assert.Equal(baseline.H, moved.H);
        Assert.Empty(evaluation.FindLostMeasures([1, 0]));
        var losing = new PlanEvaluation([Prepared(Fact(1, 5000, 1000, 2000), [5000, 0]), Prepared(Fact(2, 100, 0, 1000, 1500, 2000, 4000), [100])], preparation.Forecast);
        PlanKey original = losing.EvaluatePlan([0, 1], [0, 0], [], false);
        PlanKey changed = losing.EvaluatePlan([0, 1], [1, 0], [], false);
        Assert.Equal(original.H - 1, changed.H);
        Assert.Equal([new PlanMeasure(true, 1001, 1000, 2001, 2000)], losing.FindLostMeasures([1, 0]));
        Assert.False(changed.PreservesBaseline(original));
    }

    [Fact]
    public void FullEvaluationCombinesCoverageConflictsAndDeterministicLedgerOrder()
    {
        var preparation = new TextLayoutPreparation<string>(new RoomPointIndex<string>(), false);
        ChainFact first = Fact(1, 0, 0, 1);
        ChainFact second = Fact(2, 10000, 0, 1000);
        var obstacle = new LabelQuad(new LabelPoint(UnitManager.MmToFoot(500), 0), new LabelPoint(1, 0), 10, 10);
        var evaluation = new PlanEvaluation([Prepared(first, [0], new LabelObstacles([new LabelObstacle(obstacle, "body")])), Prepared(second, [10000])], preparation.Forecast);
        PlanKey result = evaluation.EvaluatePlan([1, 0], [0, 0], [], true);
        Assert.Equal(evaluation.R0.Count, result.H);
        Assert.True(result.C > 0);
        Assert.True(result.U > 0);
        Assert.Equal(["#1@0", "#2@500"], evaluation.LastConflicts.Names);
        ConflictReport previous = evaluation.LastConflicts;
        PlanKey repeated = evaluation.EvaluatePlan([0, 1], [0, 0], [], true);
        Assert.Equal(result, repeated);
        Assert.Equal(previous.Names, evaluation.LastConflicts.Names);
        Assert.Equal([0, 1], evaluation.LastConflicts.Inputs.Select(label => label.ChainId));
        Assert.Equal([0, 1], evaluation.LastConflicts.Inputs.Select(label => label.Id));
    }
    [Fact]
    public void LabelCacheDistinguishesRetainedMasksAtTheSameAxis()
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
        Assert.True(evaluation.GetMaximumLabelWidthMm(0) > 0);
        evaluation.EvaluatePlan([0, 1], [0, 0], [], false);
        int baselineLabels = evaluation.LastLabels;
        evaluation.EvaluatePlan([0, 1], [0, 1], [], false);
        Assert.Equal(baselineLabels + 2, evaluation.LastLabels);
        Assert.Equal(1, calls.Count(call => call == (1, 2)));
        Assert.Equal(1, calls.Count(call => call == (1, 4)));
        int count = calls.Count;
        evaluation.EvaluatePlan([0, 1], [0, 0], [], false);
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

        PlanKey result = evaluation.EvaluatePlan([0], [0], [], false);

        LabelCandidate candidate = Assert.Single(evaluation.LastConflicts.Final);
        Assert.Equal(LabelGeometry.CountObstacleHits(candidate.Frame, frames), result.C);
    }

}
