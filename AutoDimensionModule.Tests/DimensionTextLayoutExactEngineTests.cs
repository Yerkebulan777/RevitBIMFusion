using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextLayoutExactEngineTests
{
    private const double Width = 10;
    private const double Height = 4;
    private static readonly TextOutlineSizing Sizing = new(Width, Height);
    private static readonly TopologyPoint Right = new(1, 0);
    private static readonly TopologyPoint Up = new(0, 1);
    private static readonly TopologyPoint Down = new(0, -1);

    // --- Стадия 1: FIT ---

    [Fact]
    public void FitPlacementsDoNotDependOnProcessingOrder()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80), Long(3, 120));
        int[][] orders =
        [
            [0, 1, 2, 3],
            [3, 2, 1, 0],
            [2, 0, 3, 1],
            [1, 3, 0, 2],
        ];

        var expected = new Dictionary<int, TopologyPoint>();
        foreach (int[] order in orders)
        {
            var engine = new DimensionTextLayoutExactEngine(MakeInput(line));
            IReadOnlyList<DimensionTextLayoutDecision> decisions = engine.FixFit(order);
            Assert.Equal(4, decisions.Count);
            foreach (DimensionTextLayoutDecision decision in decisions)
            {
                if (expected.TryGetValue(decision.SegmentIndex, out TopologyPoint known))
                {
                    Assert.Equal(known, decision.Position);
                }
                else
                {
                    expected[decision.SegmentIndex] = decision.Position;
                }
            }
        }
    }

    [Fact]
    public void FitTextsNeverIntersectEachOther()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80), Long(3, 120));
        var engine = new DimensionTextLayoutExactEngine(MakeInput(line));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = engine.FixFit([3, 1, 0, 2]);

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        for (int i = 0; i < decisions.Count; i++)
        {
            for (int j = i + 1; j < decisions.Count; j++)
            {
                Assert.False(decisions[i].Outline.Intersects(decisions[j].Outline));
            }
        }
    }

    [Fact]
    public void FitPrefersCenterThenNearestFreeSlot()
    {
        DimensionTextLayoutOptions options = Default() with { FitSlots = new List<int> { 0, 1, 2, -1 } };
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80));

        DimensionTextLayoutDecision free = PlaceFit(options, line, []);
        Assert.Equal(new TopologyPoint(40, 0), free.Position);
        Assert.Equal(1, free.ParallelAttempts);

        DimensionTextLayoutDecision nearest = PlaceFit(options, line, [Box(38.5, -1.2, 41.5, 1.2)]);
        Assert.Equal(new TopologyPoint(50, 0), nearest.Position);
        Assert.Equal(2, nearest.ParallelAttempts);
    }

    [Fact]
    public void BlockedCenterFallsBackToClosestAvailableSlot()
    {
        DimensionTextLayoutOptions options = Default() with { FitSlots = new List<int> { 0, 1, 2, -1 } };
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80));
        var blockers = new[]
        {
            Box(38.5, -1.2, 41.5, 1.2),
            Box(48.1, -1.2, 52.0, 1.2),
        };

        DimensionTextLayoutDecision decision = PlaceFit(options, line, blockers);

        Assert.True(decision.IsPlaced);
        Assert.Equal(new TopologyPoint(30, 0), decision.Position);
        Assert.Equal(3, decision.ParallelAttempts);
    }

    [Fact]
    public void BlockedFitUsesPolicyLeaderOrReset()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80));
        var blockers = new[] { Box(38.5, -2.1, 41.5, 2.1) };

        DimensionTextLayoutOptions leader = Default() with { FitObstaclePolicy = FitObstaclePolicy.Leader };
        DimensionTextLayoutDecision ontoLeader = Plan(line, leader, blockers)[1];
        Assert.True(ontoLeader.IsPlaced);
        Assert.True(ontoLeader.RequiresLeader);
        Assert.Equal(0, ontoLeader.ParallelAttempts);
        Assert.Equal(1, ontoLeader.PerpendicularAttempts);

        DimensionTextLayoutOptions reset = Default() with { FitObstaclePolicy = FitObstaclePolicy.Reset };
        DimensionTextLayoutDecision ontoReset = Plan(line, reset, blockers)[1];
        Assert.False(ontoReset.IsPlaced);
        Assert.Equal(1, ontoReset.ParallelAttempts);
        Assert.Equal(0, ontoReset.PerpendicularAttempts);
    }

    // --- Стадия 0: классификация по индивидуальной ширине (D3) ---

    [Fact]
    public void ClassificationUsesPerSegmentWidth()
    {
        // Длина 8: сегмент шириной 6 — FIT, шириной 10 — SHORT.
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up,
            new DimensionTextLayoutSegment(0, 8, new TopologyPoint(0, 0)),
            new DimensionTextLayoutSegment(1, 8, new TopologyPoint(30, 0)),
            new DimensionTextLayoutSegment(2, 8, new TopologyPoint(60, 0)));
        double[] widths = [6, 10, 6];

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default(), widths: widths);

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.Equal(0, decisions[0].Position.Y);
        Assert.Equal(2 * Height, decisions[1].Position.Y);
        Assert.Equal(0, decisions[2].Position.Y);
    }

    // --- Стадия 2: лестница ---

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void LadderPlacesShortRunsWithoutOverlap(int example)
    {
        (double[] centers, double[] widthSet) = FlowExamples()[example];
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up,
            Short(0, centers[0]), Short(1, centers[1]), Short(2, centers[2]), Short(3, centers[3]));
        DimensionTextLayoutOptions options = Default() with
        {
            TerminalAllowPerp = true,
            RowAlongRule = RowAlongRule.SegmentCenter,
        };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options, widths: widthSet);

        AssertNoMutualIntersects(decisions);
    }

    [Fact]
    public void LadderPlacesOverlappingRunOnRowsWithoutOverlap()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up,
            Short(0, 0), Short(1, 6), Short(2, 12), Short(3, 18));
        DimensionTextLayoutOptions options = Default() with
        {
            TerminalAllowPerp = true,
            RowAlongRule = RowAlongRule.SegmentCenter,
            PerpLevels = new List<int> { 2, -2 },
        };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options);

        AssertNoMutualIntersects(decisions);
    }

    [Fact]
    public void NonBipartiteRunEvictsOneTextToLeaderColumn()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up,
            Short(0, 0), Short(1, 3), Short(2, 6));
        DimensionTextLayoutOptions options = Default() with
        {
            TerminalAllowPerp = true,
            RowAlongRule = RowAlongRule.SegmentCenter,
            PerpLevels = new List<int> { 2, -2 },
        };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options);

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        int rows = decisions.Count(decision => Math.Abs(decision.Position.Y) - (2 * Height) < 1e-9);
        int cells = decisions.Count(decision => decision.Position.Y > (2 * Height));
        Assert.Equal(2, rows);
        Assert.Equal(1, cells);
    }

    [Fact]
    public void BlockedRowsAndColumnEndWithoutSpace()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up,
            Short(0, 0), Short(1, 5));
        // Запрет всех рядов и обеих колонок лидеров.
        var blockers = new[] { Box(-1000, -100, 1000, -5.9), Box(-1000, 5.9, 1000, 100) };
        DimensionTextLayoutOptions options = Default() with { TerminalAllowPerp = true };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options, blockers);

        Assert.All(decisions, decision =>
        {
            Assert.False(decision.IsPlaced);
            Assert.Equal(0, decision.ParallelAttempts);
            Assert.Equal(6, decision.PerpendicularAttempts);
        });
    }

    [Fact]
    public void RowsStayOutsideInlineBandAndDoNotConflictWithFitAndTerminals()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up,
            Short(0, 0),
            new DimensionTextLayoutSegment(1, 40, new TopologyPoint(30, 0)),
            Short(2, 60),
            Short(3, 65),
            Short(4, 90));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default());

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.Equal(0, decisions[0].Position.Y);
        Assert.Equal(0, decisions[1].Position.Y);
        Assert.Equal(0, decisions[4].Position.Y);
        Assert.True(decisions[2].RequiresLeader);
        Assert.True(decisions[3].RequiresLeader);
        Assert.True(decisions[2].Position.X >= 60);
        Assert.True(decisions[3].Position.X >= 65);
        for (int i = 0; i < decisions.Count; i++)
        {
            double level = Math.Abs(decisions[i].Position.Y);
            Assert.True(level == 0 || level >= 2 * Height, $"Текст {i} в полосе inline: Y = {level}");
            for (int j = i + 1; j < decisions.Count; j++)
            {
                Assert.False(decisions[i].Outline.Intersects(decisions[j].Outline));
            }
        }
    }

    [Fact]
    public void LeftEndShortGroupShiftsOnlyTowardStart()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 5), Short(2, 10), Long(3, 50));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default());

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.True(decisions[0].Position.X <= 0);
        Assert.True(decisions[1].Position.X <= 5);
        Assert.True(decisions[2].Position.X <= 10);
        Assert.Equal(0, decisions[0].Position.Y);
        Assert.False(decisions[0].RequiresLeader);
    }

    [Fact]
    public void RightEndShortGroupShiftsOnlyTowardEnd()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Short(1, 40), Short(2, 45), Short(3, 50));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default());

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.True(decisions[1].Position.X >= 40);
        Assert.True(decisions[2].Position.X >= 45);
        Assert.True(decisions[3].Position.X >= 50);
        Assert.Equal(0, decisions[3].Position.Y);
        Assert.False(decisions[3].RequiresLeader);
    }

    // --- Концевые сегменты (D2 / T1) ---

    [Fact]
    public void TerminalShortsStayInlineWithoutLeaders()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 10), Short(2, 20));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default());

        // 3 SHORT длиной 5, эталон 10: m = min((10+5)/3, 10) = 5; концевые EdgeRanks сдвигаются на 2m.
        Assert.True(decisions[0].IsPlaced);
        Assert.Equal(new TopologyPoint(-10, 0), decisions[0].Position);
        Assert.False(decisions[0].RequiresLeader);
        Assert.Equal(1, decisions[0].ParallelAttempts);
        Assert.Equal(0, decisions[0].PerpendicularAttempts);

        Assert.True(decisions[2].IsPlaced);
        Assert.Equal(new TopologyPoint(30, 0), decisions[2].Position);
        Assert.False(decisions[2].RequiresLeader);

        Assert.True(decisions[1].IsPlaced);
        Assert.Equal(2 * Height, decisions[1].Position.Y);
        Assert.True(decisions[1].RequiresLeader);
        Assert.Equal(5, decisions[1].PerpendicularAttempts);
    }

    [Fact]
    public void ShortGroupModuleIgnoresNeighboringFitLengths()
    {
        // Цепочка: FIT 40 + два SHORT 5. Группа коротких даёт m = min((10+5)/3, 10) = 5,
        // а не среднее по всей цепочке (22.5) → m = 10. EdgeRanks: сдвиг ±1·m.
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Short(1, 40), Short(2, 50), Long(3, 90));

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default());

        Assert.True(decisions[1].IsPlaced);
        Assert.True(decisions[2].IsPlaced);
        Assert.Equal(35, decisions[1].Position.X);
        Assert.Equal(55, decisions[2].Position.X);
    }

    [Fact]
    public void TerminalAllowPerpJoinsTerminalsToTheRunFlow()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 10), Short(2, 20));
        DimensionTextLayoutOptions options = Default() with { TerminalAllowPerp = true };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options);

        Assert.All(decisions, decision =>
        {
            Assert.True(decision.IsPlaced);
            Assert.NotEqual(0, decision.Position.Y);
        });
    }

    // --- Стадия 2: колонка выносок (first-fit) ---

    [Fact]
    public void PlacedLeadersDoNotProperlyIntersect()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Short(0, 0), Short(1, 5), Short(2, 10), Short(3, 15));
        DimensionTextLayoutOptions options = Default() with { TerminalAllowPerp = true };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options);

        AssertNoLeaderCrossings(line, decisions);
    }

    [Fact]
    public void BlockedFitLeaderDoesNotCrossExistingLeader()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 40), Long(2, 80));
        var blockers = new[] { Box(38.5, -2.1, 41.5, 2.1) };
        var existingLeaders = new[] { new PlanarSegment(new TopologyPoint(0, 0), new TopologyPoint(80, 8)) };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default(), blockers, leaderObstacles: existingLeaders);

        // Вертикаль ячейки 1 (x=40, y=0…8) пересекает заданную выноску; first-fit без проверки
        // ставил бы туда. После проверки эта ячейка запрещена.
        Assert.False(decisions[1].IsPlaced && Math.Abs(decisions[1].Position.Y - 8) < 1e-9);
        if (decisions[1].IsPlaced)
        {
            Assert.True(decisions[1].RequiresLeader);
            AssertNoLeaderCrossings(line, decisions, existingLeaders);
        }
    }

    [Fact]
    public void LeaderLadderUsesFirstFreeCellInOrder()
    {
        // Пул из заблокированных FIT-центров: u = 0, 10, 45, 55; пары (0,1) и (2,3) касаются.
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 10), Long(2, 45), Long(3, 55));
        var blockers = new[]
        {
            Box(-2.1, -2.1, 2.1, 2.1),
            Box(7.9, -2.1, 12.1, 2.1),
            Box(42.9, -2.1, 47.1, 2.1),
            Box(52.9, -2.1, 57.1, 2.1),
        };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, Default(), blockers);

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.Equal(new[] { 1, 2, 1, 1 }, decisions.Select(static decision => decision.PerpendicularAttempts).ToArray());
    }

    [Fact]
    public void LeaderCellsAreExhaustedAtTheTailWithNoSpace()
    {
        DimensionTextLayoutLine line = HorizontalLine(
            DimensionTextChainKind.Room, Up, Long(0, 0), Long(1, 5), Long(2, 10));
        var blockers = new[]
        {
            Box(-2.1, -2.1, 2.1, 2.1),
            Box(2.9, -2.1, 7.1, 2.1),
            Box(7.9, -2.1, 12.1, 2.1),
        };
        DimensionTextLayoutOptions options = Default() with { LeaderMaxCells = 2 };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options, blockers);

        Assert.Equal(new[] { 0, 1, 2 }, decisions.Select(static decision => decision.SegmentIndex).ToArray());
        Assert.Equal(new[] { 1, 2 }, decisions.Take(2).Select(static decision => decision.PerpendicularAttempts).ToArray());
        Assert.False(decisions[2].IsPlaced);
        Assert.Equal(0, decisions[2].ParallelAttempts);
        Assert.Equal(2, decisions[2].PerpendicularAttempts);
    }

    [Theory]
    [InlineData(0, LeaderSide.Auto, 1)]     // 0 = Perimeter, 1 = Room (внутренние енумы — int-параметры)
    [InlineData(1, LeaderSide.Auto, 1)]
    [InlineData(0, LeaderSide.Outward, 1)]
    [InlineData(0, LeaderSide.Inward, -1)]
    [InlineData(1, LeaderSide.Outward, -1)]
    [InlineData(1, LeaderSide.Inward, 1)]
    public void LeaderSideFollowsAutoAndExplicitRules(
        int chainKind,
        LeaderSide side,
        int expectedSign)
    {
        var kind = (DimensionTextChainKind)chainKind;
        DimensionTextLayoutLine line = HorizontalLine(kind, Up, Long(0, 0), Long(1, 40), Long(2, 80));
        var blockers = new[] { Box(38.5, -2.1, 41.5, 2.1) };
        DimensionTextLayoutOptions options = Default() with { LeaderSide = side };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options, blockers);

        double y = decisions[1].Position.Y;
        Assert.True(Math.Sign(y) == expectedSign, $"Y = {y}, ожидаемый знак {expectedSign}");
    }

    // --- Хелперы ---

    private static (double[] Centers, double[] Widths)[] FlowExamples() =>
    [
        ([0, 5, 10, 15], new[] { 10.0, 10, 10, 10 }),   // все попарно пересекаются
        ([0, 12, 24, 36], new[] { 10.0, 8, 10, 8 }),    // смешанные пересечения
        ([0, 7, 14, 28], new[] { 12.0, 10, 12, 10 }),   // пара + изолированный
    ];

    private static void AssertNoMutualIntersects(IReadOnlyList<DimensionTextLayoutDecision> decisions)
    {
        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        for (int i = 0; i < decisions.Count; i++)
        {
            for (int j = i + 1; j < decisions.Count; j++)
            {
                Assert.False(decisions[i].Outline.Intersects(decisions[j].Outline));
            }
        }
    }

    private static void AssertNoLeaderCrossings(
        DimensionTextLayoutLine line,
        IReadOnlyList<DimensionTextLayoutDecision> decisions,
        IReadOnlyList<PlanarSegment>? existing = null)
    {
        var leaders = new List<PlanarSegment>(existing ?? []);
        foreach (DimensionTextLayoutDecision decision in decisions)
        {
            if (!decision.IsPlaced || !decision.RequiresLeader)
            {
                continue;
            }

            var leader = new PlanarSegment(line.Segments[decision.SegmentIndex].Center, decision.Position);
            foreach (PlanarSegment other in leaders)
            {
                Assert.False(
                    PlanarMath.SegmentsProperlyIntersect(leader.Start, leader.End, other.Start, other.End, 1e-9),
                    $"Выноски пересекаются: {leader} и {other}");
            }

            leaders.Add(leader);
        }
    }

    private static DimensionTextLayoutDecision PlaceFit(
        DimensionTextLayoutOptions options,
        DimensionTextLayoutLine line,
        IReadOnlyList<PlanElementOutline> blockers)
    {
        var engine = new DimensionTextLayoutExactEngine(MakeInput(line, options, blockers));
        return engine.FixFit([1]).Single(static decision => decision.SegmentIndex == 1);
    }

    private static IReadOnlyList<DimensionTextLayoutDecision> Plan(
        DimensionTextLayoutLine line,
        DimensionTextLayoutOptions options,
        IReadOnlyList<PlanElementOutline>? blockers = null,
        IReadOnlyList<double>? widths = null,
        IReadOnlyList<PlanarSegment>? leaderObstacles = null) =>
        DimensionTextLayoutExactEngine.Plan(MakeInput(line, options, blockers, widths, leaderObstacles));

    private static DimensionTextLayoutExactInput MakeInput(
        DimensionTextLayoutLine line,
        DimensionTextLayoutOptions? options = null,
        IReadOnlyList<PlanElementOutline>? blockers = null,
        IReadOnlyList<double>? widths = null,
        IReadOnlyList<PlanarSegment>? leaderObstacles = null)
    {
        double[] resolvedWidths = new double[line.Segments.Count];
        for (int i = 0; i < line.Segments.Count; i++)
        {
            resolvedWidths[i] = widths is { Count: > 0 } ? widths[i] : Width;
        }

        return new DimensionTextLayoutExactInput(
            line,
            Sizing,
            options ?? Default(),
            resolvedWidths,
            blockers ?? [],
            [],
            leaderObstacles ?? []);
    }

    private static DimensionTextLayoutLine HorizontalLine(
        DimensionTextChainKind kind, TopologyPoint perpendicular, params DimensionTextLayoutSegment[] segments) =>
        new(Right, perpendicular, kind, segments);

    private static DimensionTextLayoutSegment Short(int index, double x) => new(index, 5, new TopologyPoint(x, 0));

    private static DimensionTextLayoutSegment Long(int index, double x) => new(index, 40, new TopologyPoint(x, 0));

    private static DimensionTextLayoutOptions Default() => DimensionTextLayoutOptions.Default;

    private static PlanElementOutline Box(double minX, double minY, double maxX, double maxY) =>
        new(new TopologyPoint(minX, minY), new TopologyPoint(maxX, maxY));
}