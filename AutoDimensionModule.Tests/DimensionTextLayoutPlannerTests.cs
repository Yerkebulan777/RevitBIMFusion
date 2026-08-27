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
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room,
            Short(0, 0),
            Short(1, 10),
            Short(2, 20),
            Short(3, 30),
            Short(4, 40));

        Assert.Equal(
            new[] { 0, 4, 1, 3, 2 },
            DimensionTextLayoutPlanner.CreateTargets(line, Sizing).Select(static target => target.SegmentIndex));
    }

    [Fact]
    public void CandidateTableIsOriginThenThreeAlongThenHerringbone()
    {
        Assert.Equal(
            new OffsetCandidate[]
            {
                new(0, 0, 0),
                new(1, 0, 0),
                new(2, 0, 0),
                new(3, 0, 0),
                new(3, 1, 1),
                new(3, -2, 2),
                new(3, 3, 3),
                new(3, -4, 4),
                new(3, 5, 5),
            },
            DimensionTextLayoutPlanner.Candidates(isTerminal: false));
        Assert.Equal(
            new OffsetCandidate[]
            {
                new(0, 0, 0),
                new(1, 0, 0),
                new(2, 0, 0),
                new(3, 0, 0),
            },
            DimensionTextLayoutPlanner.Candidates(isTerminal: true));
    }

    [Fact]
    public void AlongShiftModuleIsHalfAverageOfReferenceAndAllSegmentLengths()
    {
        Assert.Equal(3.75, AlongModule(5));
        Assert.Equal(5, AlongModule(3, 20, 7));
    }

    [Fact]
    public void AlongShiftModuleDoesNotExceedReferenceWidth()
    {
        Assert.Equal(10, AlongModule(100));
    }

    [Fact]
    public void TotalAlongShiftIsNotCappedByReferenceWidth()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room,
            Up,
            Short(0, 0),
            Short(1, 10),
            Short(2, 20),
            Short(3, 30),
            Short(4, 40));
        DimensionTextLayoutTarget edge = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)[0];

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(line, edge, Sizing, [], []);

        Assert.Equal(4, edge.GroupSize - edge.RankFromEdge);
        Assert.Equal(3.75, AlongModule(5, 5, 5, 5, 5));
        Assert.Equal(new TopologyPoint(-15, 0), decision.Position);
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
            new[] { 2, 3, 0, 1 },
            DimensionTextLayoutPlanner.CreateTargets(line, Sizing).Select(static t => t.SegmentIndex));
        Assert.Equal([3], groups[0]);
        Assert.Equal([0, 1], groups[1]);
    }

    [Fact]
    public void LongSegmentsThenShortGroupsByGroupLengthAscending()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room,
            Short(0, 0),
            Short(1, 10),
            Long(2, 25),
            Short(3, 45),
            Short(4, 55),
            Short(5, 65),
            new DimensionTextLayoutSegment(6, 30, new TopologyPoint(90, 0)));

        Assert.Equal(
            new[] { 6, 2, 0, 1, 3, 5, 4 },
            DimensionTextLayoutPlanner.CreateTargets(line, Sizing).Select(static target => target.SegmentIndex));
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

        Assert.Equal(new TopologyPoint(13.75, -8), room.Position);
        Assert.Equal(new TopologyPoint(13.75, 8), perimeter.Position);
    }

    [Fact]
    public void TerminalChainSegmentHasNoPerpendicularCandidate()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 10), Short(2, 20));
        DimensionTextLayoutTarget terminal = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)[0];

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(
            line, terminal, Sizing, [], []);

        Assert.True(terminal.IsTerminal);
        Assert.Equal(new TopologyPoint(-7.5, 0), decision.Position);
        Assert.False(decision.RequiresLeader);
        Assert.Equal(0, decision.PerpendicularAttempts);
    }

    [Fact]
    public void LastTerminalShortUsesTheSameAlongShiftModule()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 10), Short(2, 20));
        DimensionTextLayoutTarget terminal = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 2);

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(line, terminal, Sizing, [], []);

        Assert.True(terminal.IsTerminal);
        Assert.Equal(new TopologyPoint(27.5, 0), decision.Position);
        Assert.False(decision.RequiresLeader);
    }

    [Fact]
    public void LoneShortKeepsCenterAlongTheLine()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Short(0, 10));
        DimensionTextLayoutTarget target = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)[0];

        DimensionTextLayoutDecision decision = DimensionTextLayoutPlanner.TryPlace(line, target, Sizing, [], []);

        Assert.True(target.IsShort);
        Assert.True(target.IsTerminal);
        Assert.Equal(new TopologyPoint(10, 0), decision.Position);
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
            Box(15.1, -1.5, 22.4, 1.5),
            Box(22.6, -1.5, 29.9, 1.5),
            Box(30.1, -1.5, 37.4, 1.5),
        ];

        DimensionTextLayoutDecision alongOnly = DimensionTextLayoutPlanner.TryPlace(line, middle, Sizing, alongBlockers, []);

        Assert.Equal(new TopologyPoint(42.5, 0), alongOnly.Position);
        Assert.Equal(3, alongOnly.ParallelAttempts);
        Assert.Equal(0, alongOnly.PerpendicularAttempts);
        Assert.False(alongOnly.RequiresLeader);

        PlanElementOutline[] allAlongBlockers =
        [
            .. alongBlockers,
            Box(37.6, -1.5, 47.4, 1.5),
        ];
        DimensionTextLayoutDecision perpendicular = DimensionTextLayoutPlanner.TryPlace(
            line, middle, Sizing, allAlongBlockers, []);

        Assert.Equal(new TopologyPoint(42.5, 4), perpendicular.Position);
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
        Assert.Equal(new TopologyPoint(35, 0), second.Position);
    }

    [Fact]
    public void TryPlaceAtAppendsBoxesWithoutRebuildingTextObstacles()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 20), Long(2, 40));
        DimensionTextLayoutTarget middle = DimensionTextLayoutPlanner.CreateTargets(line, Sizing)
            .Single(static target => target.SegmentIndex == 1);
        double alongStep = DimensionTextLayoutPlanner.AlongShiftModule(Sizing.Width, line.Segments);
        var boxes = new List<PlanElementOutline>();

        DimensionTextLayoutDecision first = DimensionTextLayoutPlanner.TryPlaceAt(line, middle, Sizing, [], boxes, alongStep);
        boxes.Add(first.Outline.ToWorldBox());
        DimensionTextLayoutDecision second = DimensionTextLayoutPlanner.TryPlaceAt(line, middle, Sizing, [], boxes, alongStep);

        Assert.Equal(new TopologyPoint(20, 0), first.Position);
        Assert.Equal(new TopologyPoint(35, 0), second.Position);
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

    private static double AlongModule(params double[] lengths)
    {
        var segments = new DimensionTextLayoutSegment[lengths.Length];
        for (int i = 0; i < lengths.Length; i++)
        {
            segments[i] = new DimensionTextLayoutSegment(i, lengths[i], default);
        }

        return DimensionTextLayoutPlanner.AlongShiftModule(Sizing.Width, segments);
    }

    private static DimensionTextLayoutSegment Short(int index, double x) => new(index, 5, new TopologyPoint(x, 0));

    private static DimensionTextLayoutSegment Long(int index, double x) => new(index, 20, new TopologyPoint(x, 0));

    private static PlanElementOutline Box(double minX, double minY, double maxX, double maxY) =>
        new(new TopologyPoint(minX, minY), new TopologyPoint(maxX, maxY));
}
