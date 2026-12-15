using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanEvaluationDimensionLineCollisionTests
{
    [Fact]
    public void NeighborDimensionLineCollisionIsDetectedDuringPlanEvaluation()
    {
        // Chain 1 at perp = 0, along 0..2000 mm. Text default is at (1000 mm, 0 mm).
        // Chain 2 is parallel, at perp = 100 mm (axis 0) or perp = 2000 mm (axis 1), along 0..2000 mm.
        ChainFact fact1 = CreateFact(1, 0, 0, 2000);
        ChainFact fact2 = CreateFact(2, 100, 0, 2000);

        // Chain 1 has a text whose default position at (1000, 0) has height such that it intersects y = 100 mm (Chain 2's line)
        // Default text frame height ~ 0.5 ft (152 mm), lifted to y ~ 100 mm.
        var chains = new PlanEvaluation.Chain[]
        {
            CreatePreparedChain(fact1, [0]),
            CreatePreparedChain(fact2, [100, 2000]),
        };

        List<LayoutLabel> PrepareLabels(ChainFact fact, LabelMetrics _, LabelPoint __)
        {
            if (fact.TraceId != 1)
            {
                return [];
            }

            var point = new LabelPoint(UnitManager.MmToFoot(1000), UnitManager.MmToFoot(fact.PerpMm));
            return [new LayoutLabel(0, 0, 0, UnitManager.MmToFoot(2000), point, point, new LabelPoint(1, 0), new LabelPoint(0, 1), 0.5, 0.5)];
        }

        var evaluation = new PlanEvaluation(chains, PrepareLabels) { CaptureLayout = true };

        // When Chain 2 is at axis 0 (perp = 100 mm), its dimension line crosses Chain 1's text,
        // and the parallel line covers every line slot: with only a dimension line in the way the text keeps its default.
        PlanEvaluation.Result colliding = evaluation.EvaluatePlan([0, 1], [0, 0], layout: true);
        LabelCandidate placedWhenColliding = colliding.Details!.Layout!.Value.Result.Placements[0]!;
        Assert.False(placedWhenColliding.HasLeader);
        Assert.Equal(0, placedWhenColliding.Row);

        // When Chain 2 is at axis 1 (perp = 2000 mm), its dimension line is far away,
        // so Chain 1's text stays at default row 0 with no leader.
        PlanEvaluation.Result clear = evaluation.EvaluatePlan([0, 1], [0, 1], layout: true);
        LabelCandidate placedWhenClear = clear.Details!.Layout!.Value.Result.Placements[0]!;
        Assert.False(placedWhenClear.HasLeader);
        Assert.Equal(0, placedWhenClear.Row);
        // The crossing must still cost the plan, so the search prefers placing chain 2 away from the text.
        Assert.Equal(1, colliding.Key.C);
        Assert.True(colliding.Key.CompareTo(clear.Key) < 0, $"{colliding.Key} vs {clear.Key}");
    }

    private static ChainFact CreateFact(int id, double perp, params double[] along) =>
        new(id, false, 1, 0, perp, [.. along.Select(value => new WitnessFact(value, -100, 100, (long)value + 1, WitnessHost.Crossing))], 3000, TraceId: id);

    private static PlanEvaluation.Chain CreatePreparedChain(ChainFact fact, double[] axesMm)
    {
        var obstacles = new LabelObstacles([]);
        var index = new PlanXyIndex(5);
        return new PlanEvaluation.Chain(fact, new LabelMetrics(0.5, 0.5), new LabelPoint(0, 1), 100, 1, axesMm, obstacles, index);
    }
}
