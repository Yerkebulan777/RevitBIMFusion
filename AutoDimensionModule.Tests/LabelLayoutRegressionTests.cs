using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelLayoutRegressionTests
{
    [Theory]
    [InlineData(0.05, 0.1, true)]
    [InlineData(0.1, 0.1, false)]
    [InlineData(0.2, 0.1, false)]
    [InlineData(-10, 0.1, true)]
    public void DisjointRangesUseChainOrderTolerance(double along, double tolerance, bool joined)
    {
        LayoutLabel first = Label(0, 0) with { Length = 10, OrderTolerance = tolerance };
        LayoutLabel second = Label(along, 40) with { Id = 1, Sequence = 1, Length = 10 };
        LabelCandidate[] defaults = [LabelCandidates.Default(first), LabelCandidates.Default(second)];
        Assert.False(LabelGeometry.Conflicts(defaults[0], defaults[1]));
        Assert.Equal(joined, LabelGeometry.Blocks(defaults[0], defaults[1]));
        long checks = 0;
        var groups = LabelLayoutGroups.Build([first, second], [[defaults[0]], [defaults[1]]], defaults, Stopwatch.StartNew(), ref checks, TimeSpan.FromSeconds(5));
        Assert.NotNull(groups);
        Assert.Equal(joined ? 1 : 2, groups.Count);
    }

    [Fact]
    public void ObstacleFilteringReachesFreeSlotBeyondWideCap()
    {
        LayoutLabel label = Label(0, 0);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var ranked = LabelCandidates.Ranked(LabelCandidates.Unranked(label, role, LabelSearchRange.Wide), int.MaxValue);
        var blocked = ranked.Take(LabelLayoutConfig.MaxCandidatesPerLabel)
            .Select(c => new LabelBox(c.Box.MinX + 0.01, c.Box.MinY + 0.04, c.Box.MaxX - 0.01, c.Box.MaxY - 0.01)).ToArray();
        Assert.All(ranked.Take(96), c => Assert.Contains(blocked, b => LabelGeometry.IntersectsObstacle(c, b)));
        var free = ranked.First(c => blocked.All(b => !LabelGeometry.IntersectsObstacle(c, b)));
        Assert.True(ranked.ToList().IndexOf(free) >= 96);
        var result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromSeconds(5));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(free.CandidateKey, result.Placements[0]!.CandidateKey);
        Assert.Equal(LabelRejectReason.None, Assert.Single(result.Records).RejectReason);
    }

    [Fact]
    public void FeasibleStandardPhaseBDoesNotSearchRecoveryPhaseA()
    {
        LayoutLabel label = Label(0, 0);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var blocked = LabelCandidates.Unranked(label, role, LabelSearchRange.Standard)
            .Where(c => c.Phase == 0)
            .Select(c => new LabelBox(c.Box.MinX + 0.01, 0.04, c.Box.MaxX - 0.01, 0.09)).ToArray();
        var recoveryA = LabelCandidates.Build(label, role, range: LabelSearchRange.Recovery)
            .First(c => c.Phase == 0 && blocked.All(b => !LabelGeometry.IntersectsObstacle(c, b)));
        var result = LabelBatchLayout.Run([label], [blocked], TimeSpan.FromSeconds(5));
        var standardB = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(1, standardB.Phase);
        Assert.True(recoveryA.Step > 5);
        Assert.True(LabelGroupSolver.CompareLayouts([recoveryA], [standardB]) < 0);
        Assert.True(recoveryA.DistanceFromDefault > standardB.DistanceFromDefault);
    }

    [Fact]
    public void FeasibleStandardOppositeDoesNotSearchRecoveryPreferred()
    {
        LayoutLabel[] labels = [Label(-1000, 0), Label(0, 0) with { Id = 1, Sequence = 1 }, Label(1000, 0) with { Id = 2, Sequence = 2 }];
        LabelRole role = LabelClassifier.Classify(labels)[1];
        Assert.Equal(LabelKind.InnerShort, role.Kind);
        var blocked = LabelCandidates.Unranked(labels[1], role, LabelSearchRange.Standard)
            .Where(c => c.Side > 0)
            .Select(c => new LabelBox(c.Box.MinX + 0.01, c.Box.MinY + 0.04, c.Box.MaxX - 0.01, c.Box.MaxY - 0.01)).ToArray();
        var recovery = LabelCandidates.Build(labels[1], role, range: LabelSearchRange.Recovery)
            .First(c => c.Side > 0 && blocked.All(b => !LabelGeometry.IntersectsObstacle(c, b)));
        var result = LabelBatchLayout.Run(labels, [[], blocked, []], TimeSpan.FromSeconds(5));
        var standard = Assert.IsType<LabelCandidate>(result.Placements[1]);
        Assert.Equal(-1, standard.Side);
        Assert.True(recovery.Row > 6);
        Assert.True(LabelGroupSolver.CompareLayouts([recovery], [standard]) < 0);
        Assert.True(recovery.DistanceFromDefault > standard.DistanceFromDefault);
    }

    [Fact]
    public void PreparationConsumesViewDeadlineBeforeRecovery()
    {
        LayoutLabel label = Label(0, 0);
        var result = LabelBatchLayout.Run([label], [new SlowObstacles()], TimeSpan.FromMilliseconds(10));
        Assert.Equal(1, result.UnresolvedCount);
        var plan = Assert.Single(result.Plans);
        Assert.Equal(LabelSolveStatus.UnresolvedTimeLimit, plan.SearchStatus);
        Assert.Equal(LabelRejectReason.TimeLimit, plan.RejectReason);
        Assert.Equal(LabelRejectReason.TimeLimit, Assert.Single(result.Records).RejectReason);
        Assert.Equal(0, result.VisitedNodes);
    }

    [Fact]
    public void ZeroViewBudgetDoesNotReportObstacleExhaustion()
    {
        var result = LabelBatchLayout.Run([Label(0, 0)], [[]], TimeSpan.Zero);
        Assert.Null(result.Placements[0]);
        Assert.Equal(LabelSolveStatus.UnresolvedTimeLimit, Assert.Single(result.Plans).SearchStatus);
    }

    [Fact]
    public void GroupingDoesNotStartAfterDeadline()
    {
        LayoutLabel label = Label(0, 0);
        LabelCandidate staff = LabelCandidates.Default(label);
        long checks = 0;
        var groups = LabelLayoutGroups.Build([label], [[staff]], [staff], Stopwatch.StartNew(), ref checks, TimeSpan.Zero);
        Assert.Null(groups);
        Assert.Equal(0, checks);
    }

    [Fact]
    public void RecoveryDeadlineKeepsAlreadyPlacedIndependentComponent()
    {
        LayoutLabel terminal = Label(0, 0);
        LayoutLabel pinned = Label(2000, 0) with { Id = 1, ChainId = 1, ChainKey = "pinned", Length = 10 };
        var result = LabelBatchLayout.Run([terminal, pinned], [new SlowObstacles(42), []], TimeSpan.FromMilliseconds(100));
        Assert.Null(result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelRejectReason.TimeLimit, result.Records.Single(r => r.TextKey == "chain:0").RejectReason);
        Assert.Equal(LabelRejectReason.None, result.Records.Single(r => r.TextKey == "pinned:0").RejectReason);
    }

    [Fact]
    public void RankedEnumerationMaterializesOnlyRequestedPrefixAndReusesCache()
    {
        LayoutLabel label = Label(0, 0);
        var role = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        var cache = new Dictionary<string, LabelCandidate>();
        var first = LabelCandidates.Enumerate(label, role, false, LabelSearchRange.Wide, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        var second = LabelCandidates.Enumerate(label, role, false, LabelSearchRange.Wide, cache).Take(7).ToArray();
        Assert.Equal(7, cache.Count);
        for (int i = 0; i < first.Length; i++)
        {
            Assert.Same(first[i], second[i]);
        }
    }

    [Fact]
    public void GroupingMatchesExhaustiveDependencyGraph()
    {
        var random = new Random(734);
        for (int sample = 0; sample < 200; sample++)
        {
            var labels = new LayoutLabel[6];
            var pools = new IReadOnlyList<LabelCandidate>[6];
            var defaults = new LabelCandidate[6];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = Label(random.Next(30), i * 100) with
                {
                    Id = i, Sequence = i, OrderTolerance = random.Next(3) * 0.75
                };
                defaults[i] = LabelCandidates.Default(labels[i]);
                pools[i] = [defaults[i], defaults[i] with { AlongCoordinate = random.Next(30), CandidateKey = "other" }];
            }

            var connected = new bool[6, 6];
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    connected[i, j] = i == j || pools[i].Any(a => pools[j].Any(b => LabelGeometry.Blocks(a, b)));
                }
            }

            for (int k = 0; k < 6; k++)
            {
                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j < 6; j++)
                    {
                        connected[i, j] |= connected[i, k] && connected[k, j];
                    }
                }
            }

            long checks = 0;
            var groups = LabelLayoutGroups.Build(labels, pools, defaults, Stopwatch.StartNew(), ref checks, TimeSpan.FromSeconds(5));
            Assert.NotNull(groups);
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    Assert.Equal(connected[i, j], groups.Any(g => g.Contains(i) && g.Contains(j)));
                }
            }
        }
    }
    private sealed class SlowObstacles(int delayAt = 1) : IReadOnlyList<LabelBox>
    {
        private int _reads;
        public int Count => 1;
        public LabelBox this[int index]
        {
            get
            {
                if (++_reads == delayAt)
                {
                    Thread.Sleep(150);
                }
                return new LabelBox(-1000, -1000, 1000, 1000);
            }
        }

        public IEnumerator<LabelBox> GetEnumerator()
        {
            yield return this[0];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
    [Fact]
    public void UnresolvedComponentDiagnosticsDoNotScanCandidateNeighborPairs()
    {
        LayoutLabel label = Label(0, 0);
        var pool = LabelCandidates.Build(label, new LabelRole(LabelKind.TerminalShort, AlongEscape.Both));
        var neighbors = new UnresolvedNeighbors();
        Assert.Equal(0, LabelLayoutDiagnostics.RejectedByLabel(pool, null, neighbors, 0));
        Assert.Equal(0, neighbors.Reads);
    }

    private sealed class UnresolvedNeighbors : IReadOnlyList<LabelCandidate?>
    {
        internal int Reads { get; private set; }
        public int Count => 10_000;
        public LabelCandidate? this[int index]
        {
            get
            {
                Reads++;
                return null;
            }
        }

        public IEnumerator<LabelCandidate?> GetEnumerator()
        {
            for (int i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(72)]
    [InlineData(96)]
    public void NarrowDomainsRetainsOnlyCompatibleLastCandidateAcrossMaskBoundary(int count)
    {
        LabelCandidate earlier = LabelCandidates.Default(Label(count - 2, 0) with { OrderTolerance = 1 });
        var later = new LabelCandidate[count];
        for (int i = 0; i < count; i++)
        {
            later[i] = LabelCandidates.Default(Label(i, 40) with { Sequence = 1 });
        }

        var result = LabelGroupSolver.Solve([[earlier], later], null, TimeSpan.FromSeconds(5), 100_000);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 0, count - 1 }, result.Choices);
        Assert.False(LabelGeometry.Blocks(earlier, later[result.Choices[1]]));
    }
    private static LayoutLabel Label(double x, double y) =>
        new(0, 0, 0, 0.01, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.1, 0.1, TerminalGap: 20, ChainKey: "chain", RowPitch: 10, InnerAlongStep: 20);
}
