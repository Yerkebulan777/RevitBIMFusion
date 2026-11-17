using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class OutlineObstacleSideTests
{
    private const double HeightFt = 0.5;

    // Line along X at perp 0, 0..2000 mm; outline = line length x H on the shift-normal (Sign) side only.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(-1, 0)]
    public void OutlineCountsOnlyObstaclesOnShiftSide(double sign, int expected)
    {
        var aboveLine = new LabelQuad(new LabelPoint(UnitManager.MmToFoot(1000), HeightFt / 2), new LabelPoint(1, 0), 0.05, 0.05);

        Assert.Equal(expected, PlanEvaluation.CountOutlineObstacleHits(CreateChain(sign, aboveLine), 0));
    }

    [Fact]
    public void FlippingSideMovesTheOutline()
    {
        var belowLine = new LabelQuad(new LabelPoint(UnitManager.MmToFoot(1000), -HeightFt / 2), new LabelPoint(1, 0), 0.05, 0.05);

        Assert.Equal(0, PlanEvaluation.CountOutlineObstacleHits(CreateChain(1, belowLine), 0));
        Assert.Equal(1, PlanEvaluation.CountOutlineObstacleHits(CreateChain(-1, belowLine), 0));
    }

    private static PlanEvaluation.Chain CreateChain(double sign, params LabelQuad[] frames)
    {
        var fact = new ChainFact(1, false, 1, 0, 0, [new WitnessFact(0, -100, 100, 1, WitnessHost.Crossing), new WitnessFact(2000, -100, 100, 2, WitnessHost.Crossing)], [], 3000, "", 0, TraceId: 1);
        var obstacles = new LabelObstacles([.. frames.Select(static frame => new LabelObstacle(frame, "text"))]);
        return new PlanEvaluation.Chain(fact, new LabelMetrics(HeightFt, 0.5), new LabelPoint(0, sign), 100, sign, [0], obstacles, PlanXyIndex.FromQuads(obstacles.Frames, 5));
    }
}
