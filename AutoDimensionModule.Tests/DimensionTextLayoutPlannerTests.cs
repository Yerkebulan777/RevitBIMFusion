using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextLayoutPlannerTests
{
    private static readonly TextOutlineSizing Sizing = new(Width: 10, Height: 4);
    private static readonly TopologyPoint Right = new(1, 0);
    private static readonly TopologyPoint Up = new(0, 1);
    private static readonly TopologyPoint Down = new(0, -1);

    [Fact]
    public void FiveShortSegmentsAreAppliedFromBothGroupEdgesTowardCenter()
    {
        IReadOnlyList<int> order = DimensionTextLayoutPlanner.GroupOrder(5);

        Assert.Equal(new[] { 0, 4, 1, 3, 2 }, order);
    }

    [Fact]
    public void GroupOfFiveUsesFiveFourAndThreeParallelSteps()
    {
        Assert.Equal(5, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 1));
        Assert.Equal(4, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 2));
        Assert.Equal(3, DimensionTextLayoutPlanner.ParallelStepCount(groupSize: 5, rankFromEdge: 3));
    }

    [Fact]
    public void PerpendicularRetriesAlternateAndGrow()
    {
        Assert.Equal(new[] { 1, -2, 3, -4, 5 }, DimensionTextLayoutPlanner.PerpendicularRetryMultipliers());
    }

    [Fact]
    public void ShortRunSplitsOnLongSegmentIntoMaximalGroups()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room,
            Short(0, 0),
            Short(1, 10),
            Long(2, 25),
            Short(3, 40));

        int[][] groups = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Where(static target => target.IsShort)
            .GroupBy(static target => target.GroupSize == 2 ? 0 : 1)
            .Select(static grouping => grouping.Select(static target => target.SegmentIndex).ToArray())
            .ToArray();

        Assert.Equal(
            new[] { 0, 1, 2, 3 },
            DimensionTextLayoutPlanner.CreateTargets(line, Sizing).Select(static t => t.SegmentIndex));
        Assert.Equal([0, 1], groups[0]);
        Assert.Equal([3], groups[1]);
    }

    [Fact]
    public void RoomUsesInwardPerpendicularAndPerimeterUsesOutward()
    {
        DimensionTextLayoutTarget middle = MiddleOfThreeShorts();
        var emptyElements = Array.Empty<PlanElementOutline>();
        var emptyTexts = Array.Empty<TextOutline>();

        DimensionTextLayoutDecision room = DimensionTextLayoutPlanner.TryPlace(
            HorizontalLine(DimensionTextChainKind.Room, Down, Short(0, 0), Short(1, 10), Short(2, 20)),
            middle,
            Sizing,
            emptyElements,
            emptyTexts);
        DimensionTextLayoutDecision perimeter = DimensionTextLayoutPlanner.TryPlace(
            HorizontalLine(DimensionTextChainKind.Perimeter, Up, Short(0, 0), Short(1, 10), Short(2, 20)),
            middle,
            Sizing,
            emptyElements,
            emptyTexts);

        Assert.Equal(new TopologyPoint(30, -8), room.Position);
        Assert.Equal(new TopologyPoint(30, 8), perimeter.Position);
    }

    [Fact]
    public void TerminalChainSegmentHasNoPerpendicularCandidate()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 10), Short(2, 20));
        DimensionTextLayoutTarget terminal = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)[0];

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(
            line, terminal, Sizing, [], []);

        Assert.True(terminal.IsTerminal);
        Assert.Equal(0, decision.Position.Y);
        Assert.False(decision.RequiresLeader);
        Assert.Equal(0, decision.PerpendicularAttempts);
    }

    [Fact]
    public void LongSegmentKeepsFreeDefaultPosition()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 20), Long(2, 40));
        DimensionTextLayoutTarget middle = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(line, middle, Sizing, [], []);

        Assert.False(middle.IsShort);
        Assert.Equal(new TopologyPoint(20, 0), decision.Position);
        Assert.Equal(0, decision.ParallelAttempts);
        Assert.Equal(0, decision.PerpendicularAttempts);
        Assert.False(decision.RequiresLeader);
    }

    [Fact]
    public void BlockedLongSegmentTriesThreeAlongWidthsBeforePerpendicular()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 20), Long(2, 40));
        DimensionTextLayoutTarget middle = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);
        PlanElementOutline[] alongBlockers =
        [
            Box(15.1, -1.5, 24.9, 1.5),
            Box(25.1, -1.5, 34.9, 1.5),
            Box(35.1, -1.5, 44.9, 1.5),
        ];

        DimensionTextLayoutDecision alongOnly = DimensionTextLayoutPlanner.TryPlace(line, middle, Sizing, alongBlockers, []);

        Assert.Equal(new TopologyPoint(50, 0), alongOnly.Position);
        Assert.Equal(3, alongOnly.ParallelAttempts);
        Assert.Equal(0, alongOnly.PerpendicularAttempts);
        Assert.False(alongOnly.RequiresLeader);

        PlanElementOutline[] allAlongBlockers =
        [
            .. alongBlockers,
            Box(45.1, -1.5, 54.9, 1.5),
        ];
        DimensionTextLayoutDecision perpendicular = DimensionTextLayoutPlanner.TryPlace(
            line, middle, Sizing, allAlongBlockers, []);

        Assert.Equal(new TopologyPoint(50, 4), perpendicular.Position);
        Assert.Equal(3, perpendicular.ParallelAttempts);
        Assert.Equal(1, perpendicular.PerpendicularAttempts);
        Assert.True(perpendicular.RequiresLeader);
    }

    [Fact]
    public void UnsuccessfulDecisionDoesNotMutateTextObstacles()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 20), Long(2, 40));
        DimensionTextLayoutTarget middle = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);
        var texts = new List<TextOutline>
        {
            new(new TopologyPoint(20, 0), Right, 10, 4),
        };

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(
            line, middle, Sizing, [Box(-100, -100, 200, 100)], texts);

        Assert.False(decision.IsPlaced);
        Assert.Single(texts);
    }

    [Fact]
    public void PlacedOutlineBlocksTheSameCandidateOnTheNextCall()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 20), Long(2, 40));
        DimensionTextLayoutTarget middle = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);

        DimensionTextLayoutDecision first = DimensionTextLayoutPlanner.TryPlace(line, middle, Sizing, [], []);
        DimensionTextLayoutDecision second = DimensionTextLayoutPlanner.TryPlace(line, middle, Sizing, [], [first.Outline]);

        Assert.True(first.IsPlaced);
        Assert.Equal(new TopologyPoint(20, 0), first.Position);
        Assert.True(second.IsPlaced);
        Assert.Equal(new TopologyPoint(40, 0), second.Position);
    }

    private static DimensionTextLayoutTarget MiddleOfThreeShorts()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Down, Short(0, 0), Short(1, 10), Short(2, 20));
        return DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);
    }

    private static DimensionTextLayoutLine HorizontalLine(DimensionTextChainKind kind, params DimensionTextLayoutSegment[] segments) =>
        HorizontalLine(kind, Up, segments);

    private static DimensionTextLayoutLine HorizontalLine(DimensionTextChainKind kind, TopologyPoint perpendicular, params DimensionTextLayoutSegment[] segments) =>
        new(Right, perpendicular, kind, segments);

    private static DimensionTextLayoutSegment Short(int index, double x) => new(index, 5, new TopologyPoint(x, 0));

    private static DimensionTextLayoutSegment Long(int index, double x) => new(index, 20, new TopologyPoint(x, 0));

    private static PlanElementOutline Box(double minX, double minY, double maxX, double maxY) =>
        new(new TopologyPoint(minX, minY), new TopologyPoint(maxX, maxY));
}
