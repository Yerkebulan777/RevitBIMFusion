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

    // --- Стадия 1: Лемма 1 ---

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

    // --- Стадия 2: пролёты ---

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RunFlowMatchesBruteForceOptimum(int example)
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
        var runTexts = Enumerable.Range(0, 4)
            .Select(i => (Index: i, U: (double)centers[i], W: widthSet[i], C: (double)centers[i]))
            .ToList();
        (int drops, double cost) = BruteForceRowOptimum(runTexts, options);
        (int engineDrops, double engineCost) = MeasureRunPlaced(decisions, runTexts, options);

        Assert.Equal(0, engineDrops);
        Assert.Equal(drops, engineDrops);
        Assert.Equal(cost, engineCost);
    }

    [Fact]
    public void TwoRowColoringMatchesBruteForceOnOverlappingRun()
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
        var runTexts = Enumerable.Range(0, 4)
            .Select(i => (Index: i, U: (double)(6 * i), W: Width, C: (double)(6 * i)))
            .ToList();
        (int drops, double cost) = BruteForceRowOptimum(runTexts, options);
        (int engineDrops, double engineCost) = MeasureRunPlaced(decisions, runTexts, options);

        Assert.Equal(0, engineDrops);
        Assert.Equal(drops, engineDrops);
        Assert.Equal(cost, engineCost);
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
    public void MaxRunSizeSendsTailToLeaderColumn()
    {
        DimensionTextLayoutLine line = HorizontalLine(DimensionTextChainKind.Room, Up,
            Short(0, 0), Short(1, 5), Short(2, 10), Short(3, 15));
        DimensionTextLayoutOptions options = Default() with { MaxRunSize = 2, TerminalAllowPerp = true };

        IReadOnlyList<DimensionTextLayoutDecision> decisions = Plan(line, options);

        Assert.All(decisions, decision => Assert.True(decision.IsPlaced));
        Assert.Equal(2, decisions.Count(decision => decision.PerpendicularAttempts == 5));
        Assert.Equal(2, decisions.Count(decision => decision.PerpendicularAttempts is 1 or 2));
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
        Assert.Equal(2 * Height, decisions[2].Position.Y);
        Assert.Equal(2 * Height, decisions[3].Position.Y);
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

    // --- Стадия 3: колонка лидеров (Лемма 4) ---

    [Fact]
    public void LeaderDpMatchesBruteForceOrder()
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
        // Минимальная Σ d_j: [1, 2, 2, 3] = 6+12+12+18 (пары в разных ячейках, монотонно).
        Assert.Equal(new[] { 1, 2, 2, 3 }, decisions.Select(static decision => decision.PerpendicularAttempts).ToArray());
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

    private static (int Drops, double Cost) MeasureRunPlaced(
        IReadOnlyList<DimensionTextLayoutDecision> decisions,
        IReadOnlyList<(int Index, double U, double W, double C)> runTexts,
        DimensionTextLayoutOptions options)
    {
        int drops = 0;
        double cost = 0;
        foreach (DimensionTextLayoutDecision decision in decisions)
        {
            (int index, double u, _, double c) = runTexts.Single(text => text.Index == decision.SegmentIndex);
            int level = (int)Math.Round(decision.Position.Y / Height);
            if (level == 0)
            {
                drops++;
            }
            else
            {
                cost += RowCost(u, c, level, options);
            }
        }

        return (drops, cost);
    }

    private static (int Drops, double Cost) BruteForceRowOptimum(
        IReadOnlyList<(int Index, double U, double W, double C)> texts,
        DimensionTextLayoutOptions options)
    {
        int[] levels = [.. options.PerpLevels];
        int bestDrops = texts.Count + 1;
        double bestCost = double.PositiveInfinity;
        var assignment = new int[texts.Count];
        EnumerateAssignments(0);
        return (bestDrops, bestCost);

        void EnumerateAssignments(int position)
        {
            if (position == texts.Count)
            {
                if (IsValid())
                {
                    int drops = 0;
                    double total = 0;
                    for (int i = 0; i < texts.Count; i++)
                    {
                        if (assignment[i] < 0)
                        {
                            drops++;
                        }
                        else
                        {
                            total += RowCost(texts[i].U, texts[i].C, levels[assignment[i]], options);
                        }
                    }

                    if (drops < bestDrops || (drops == bestDrops && total < bestCost))
                    {
                        bestDrops = drops;
                        bestCost = total;
                    }
                }

                return;
            }

            for (int r = -1; r < levels.Length; r++)
            {
                assignment[position] = r;
                EnumerateAssignments(position + 1);
            }
        }

        bool IsValid()
        {
            for (int r = 0; r < levels.Length; r++)
            {
                List<int> onRow = Enumerable.Range(0, texts.Count)
                    .Where(i => assignment[i] == r)
                    .OrderBy(i => texts[i].U)
                    .ToList();
                for (int k = 1; k < onRow.Count; k++)
                {
                    double right = texts[onRow[k - 1]].U + (texts[onRow[k - 1]].W / 2);
                    double left = texts[onRow[k]].U - (texts[onRow[k]].W / 2);
                    if (right + options.EpsilonFt > left)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    private static double RowCost(double u, double center, int level, DimensionTextLayoutOptions options)
    {
        double alongPenalty = Math.Abs(u - center) / Math.Max(Module(), 1e-9);
        return (options.PerpWeight * Math.Abs(level)) + (options.AlongWeight * alongPenalty) + options.LeaderWeight;
    }

    private static double Module() => 1;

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
        IReadOnlyList<double>? widths = null) =>
        DimensionTextLayoutExactEngine.Plan(MakeInput(line, options, blockers, widths));

    private static DimensionTextLayoutExactInput MakeInput(
        DimensionTextLayoutLine line,
        DimensionTextLayoutOptions? options = null,
        IReadOnlyList<PlanElementOutline>? blockers = null,
        IReadOnlyList<double>? widths = null)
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
            []);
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