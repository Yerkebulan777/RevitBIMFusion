using System.Diagnostics;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;
public class LabelBatchLayoutTests
{
    [Fact]
    public void PinnedLongBuildReturnsOnlyStaffWithoutLeader()
    {
        var label = Label(0, 0, 0, 10);
        var candidates = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None), pinned: true);
        Assert.Equal(LabelCandidates.Default(label), Assert.Single(candidates));
        Assert.False(candidates[0].HasLeader);
    }

    [Fact]
    public void BottomOffsetExtendsBoxBelowTextPosition()
    {
        var label = Label(1, 0, 0, 10) with
        {
            BottomOffset = 0.4
        };
        var candidate = LabelCandidates.Default(label);
        Assert.Equal(-0.4, candidate.Box.MinY, 8);
        Assert.Equal(0.6, candidate.Box.MaxY, 8);
    }

    [Fact]
    public void FreeLongStaysWithoutLeaderWhenShortIsUnresolved()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 10), Label(1, 100, 0, 0.7)];
        IReadOnlyList<LabelBox> blocked = [new LabelBox(80, -20, 120, 20)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[], blocked];
        var result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.False(result.Placements[0]!.HasLeader);
        Assert.Equal(LabelCandidates.Default(labels[0]).Position, result.Placements[0]!.Position);
        Assert.Null(result.Placements[1]);
        Assert.Equal(1, result.UnresolvedCount);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, UnresolvedPlan(result).SearchStatus);
        Assert.Equal(LabelSolveStatus.Feasible, AppliedPlan(result).SearchStatus);
    }

    [Fact]
    public void ConflictingLongMayLeaveStaff()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 10), Label(1, 0, 0, 10) with { ChainId = 1 }];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Contains(result.Placements, candidate => candidate!.HasLeader);
    }

    [Fact]
    public void InnerShortPreferredRowsPrecedeOppositeSide()
    {
        LayoutLabel[] labels = [Short(0, 0, 0, 0), Short(1, 0.7, 0, 1), Short(2, 1.4, 0, 2)];
        LabelRole[] roles = LabelClassifier.Classify(labels);
        Assert.Equal(LabelKind.InnerShort, roles[1].Kind);
        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.Build(labels[1], roles[1]);
        Assert.InRange(candidates.Count, 1, 48);
        LabelCandidate[] preferred = [.. candidates.TakeWhile(candidate => candidate.Side > 0 && candidate.Row <= 3)];
        Assert.Equal(9, preferred.Length);
        Assert.Equal(preferred, candidates.Take(9));
        Assert.Contains(candidates, candidate => candidate.Side < 0);
        Assert.All(preferred, candidate =>
        {
            Assert.InRange(candidate.Row, 1, 3);
            Assert.Equal(1, candidate.Side);
        });
    }

    [Fact]
    public void InnerShortStaysOnPreferredSideWhenClear()
    {
        LayoutLabel[] labels = [Short(0, 0, 0, 0), Short(1, 0.7, 0, 1), Short(2, 1.4, 0, 2)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[1]!.Side);
        Assert.InRange(result.Placements[1]!.Row, 1, 3);
        AssertClear(result);
        AssertCanonicalOrder(labels, result);
    }

    [Fact]
    public void InnerShortUsesOppositeSideWhenPreferredIsBlocked()
    {
        LayoutLabel[] labels = [Short(0, 0, 0, 0), Short(1, 0.7, 0, 1), Short(2, 1.4, 0, 2)];
        IReadOnlyList<LabelBox> blocked = [new LabelBox(-50, 1, 50, 50)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[], blocked, []];
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(-1, result.Placements[1]!.Side);
        Assert.False(result.PreferencesUnproven);
        Assert.False(Assert.Single(result.Plans).PreferencesUnproven);
        AssertClear(result);
    }

    [Fact]
    public void GreedyDeadEndStillFindsKnownPoolSolution()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 10), Label(1, 2, 0, 10)];
        IReadOnlyList<LabelBox> onlyStaff = [new LabelBox(-50, 1.05, 50, 50), new LabelBox(-50, -50, 50, -0.05)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [[], onlyStaff];
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[0]!.HasLeader);
        Assert.False(result.Placements[1]!.HasLeader);
        Assert.Equal(LabelSolveStatus.Optimal, Assert.Single(result.Plans).SearchStatus);
        AssertClear(result);
    }

    [Fact]
    public void OverlappingEnvelopesWithoutCandidateConflictStaySeparate()
    {
        LayoutLabel left = RecoverableTerminal() with { ChainKey = "t" };
        LayoutLabel right = Label(1, 0, 5, 10) with { ChainId = 1, ChainKey = "n" };
        LabelRole leftRole = LabelClassifier.Classify([left])[0];
        IReadOnlyList<LabelBox> blocked = BlockedStandardTerminal(left);
        IReadOnlyList<LabelCandidate> leftPool = ClearPool(left, leftRole, LabelSearchRange.Recovery, blocked);
        IReadOnlyList<LabelCandidate> rightPool = ClearPool(right, new LabelRole(LabelKind.Fit, AlongEscape.None), LabelSearchRange.Recovery, []);
        LabelCandidate leftFallback = LabelCandidates.Default(left);
        LabelCandidate rightFallback = LabelCandidates.Default(right);
        Assert.True(EnvelopeOf(leftPool, leftFallback).Intersects(EnvelopeOf(rightPool, rightFallback)));
        LabelLayoutResult result = LabelBatchLayout.Run([left, right], [blocked, []], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(2, result.Plans.Count);
        AssertClear(result);
    }

    [Fact]
    public void CandidateConflictJoinsComponents()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 10) with { ChainKey = "a" }, Label(1, 0, 0, 10) with { ChainId = 1, ChainKey = "b" }];
        Assert.True(PoolsBlock(labels[0], labels[1]));
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Single(result.Plans);
        Assert.Equal(2, Assert.Single(result.Plans).TextKeys.Count);
    }

    [Fact]
    public void HorizontalVerticalConflictJoinsComponents()
    {
        LayoutLabel horizontal = Short(0, 0, 0, 0);
        LayoutLabel vertical = Short(1, 0, 0, 0) with
        {
            Along = new LabelPoint(0, 1),
            Normal = new LabelPoint(-1, 0),
            ChainId = 1,
            ChainKey = "v"
        };
        Assert.True(PoolsBlock(horizontal, vertical));
        LabelLayoutResult result = Run([horizontal, vertical]);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Single(result.Plans);
        AssertClear(result);
    }

    [Fact]
    public void ChainOrderJoinsTextsWithoutEnvelopeOverlap()
    {
        LayoutLabel[] labels = [Short(0, 5, 0, 0), Short(1, 0, 40, 1)];
        LabelLayoutResult result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Single(result.Plans);
        AssertClear(result);
        AssertCanonicalOrder(labels, result);
    }

    [Fact]
    public void ThousandSparseLabelsNeedNoSearch()
    {
        var labels = Enumerable.Range(0, 1000).Select(i => Label(i, i * 100, 0, 10)).ToArray();
        var timer = Stopwatch.StartNew();
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.VisitedNodes);
        Assert.All(result.Placements, candidate => Assert.False(candidate!.HasLeader));
        Assert.All(result.Plans, plan => Assert.Equal(LabelSolveStatus.Feasible, plan.SearchStatus));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Sparse layout took {timer.Elapsed}.");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(12)]
    public void ShortRunIsCompletelyCollisionFree(int count)
    {
        var labels = Enumerable.Range(0, count).Select(i => Label(i, i * 0.7, 0, 0.7) with
        {
            ChainId = 0,
            Sequence = i,
            RowPitch = LabelLayoutConfig.RowPitch(1, 1)
        }).ToArray();
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        AssertClear(result);
        AssertCanonicalOrder(labels, result);
    }

    [Fact]
    public void DenseIndependentGroupsStayWithinBudget()
    {
        var labels = new List<LayoutLabel>();
        for (int group = 0; group < 8; group++)
        {
            double originX = group * 200;
            for (int i = 0; i < 4; i++)
            {
                int id = labels.Count;
                labels.Add(Short(id, originX + (i * 0.7), 0, i) with { ChainId = group });
            }
        }

        var timer = Stopwatch.StartNew();
        LabelLayoutResult result = LabelBatchLayout.Run(labels, EmptyObstacles(labels.Count), TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        timer.Stop();
        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.VisitedNodes < LabelLayoutConfig.NodeLimit);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Dense groups took {timer.Elapsed}.");
        AssertClear(result);
    }

    [Fact]
    public void PathologicalComponentIsBoundedByBudgetAndPairs()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, 40).Select(i => Short(i, i * 0.05, 0, i))];
        Assert.True(labels.Length > LabelLayoutConfig.SmallGroupSize);
        var timer = Stopwatch.StartNew();
        LabelLayoutResult result = LabelBatchLayout.Run(labels, EmptyObstacles(labels.Length), TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        timer.Stop();
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Pathological component took {timer.Elapsed}.");
        Assert.True(result.VisitedNodes <= LabelLayoutConfig.NodeLimit * 4);
        Assert.True(result.LimitedGroups >= 1 || result.UnresolvedCount > 0);
    }

    [Fact]
    public void LargeComponentDoesNotMarkPreferencesUnprovenWhenPreferredIsImpossible()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, LabelLayoutConfig.SmallGroupSize + 1).Select(i => Short(i, i * 5.0, 0, i))];
        Assert.True(labels.Length > LabelLayoutConfig.SmallGroupSize);
        IReadOnlyList<LabelBox> blocked = [new LabelBox(-50, 1, 50, 50)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = Enumerable.Repeat(blocked, labels.Length).ToArray();
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Contains(result.Placements, candidate => candidate!.Side < 0);
        Assert.False(result.PreferencesUnproven);
        Assert.All(result.Plans, plan => Assert.False(plan.PreferencesUnproven));
        AssertClear(result);
    }

    [Fact]
    public void LargeComponentWithoutGreedySeedIsUnresolvedLimitNotFeasible()
    {
        LayoutLabel[] labels = [.. Enumerable.Range(0, LabelLayoutConfig.SmallGroupSize + 1).Select(i => Label(i, i * 2, 0, 10) with
        {
            ChainId = 0,
            Sequence = i
        })];
        Assert.True(labels.Length > LabelLayoutConfig.SmallGroupSize);
        IReadOnlyList<LabelBox> onlyStaff = [new LabelBox(-50, 1.05, 50, 50), new LabelBox(-50, -50, 50, -0.05)];
        var obstacles = new IReadOnlyList<LabelBox>[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            obstacles[i] = i == 1 ? onlyStaff : [];
        }

        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(LabelLayoutConfig.ViewBudgetMs));
        Assert.Equal(labels.Length, result.UnresolvedCount);
        LabelComponentPlan plan = Assert.Single(result.Plans);
        Assert.True(plan.SearchStatus is LabelSolveStatus.UnresolvedTimeLimit or LabelSolveStatus.UnresolvedResourceLimit, plan.SearchStatus.ToString());
        Assert.NotEqual(LabelSolveStatus.Feasible, plan.SearchStatus);
        Assert.NotEqual(LabelSolveStatus.UnresolvedCandidateSet, plan.SearchStatus);
        Assert.All(plan.Chosen, candidate => Assert.Null(candidate));
    }

    [Fact]
    public void PerpendicularCornerIsSolvedTogether()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.7, 0, 0.7) with
        {
            ChainId = 0,
            Sequence = 1
        }, Label(2, -1, -0.7, 0.7) with
        {
            Along = new LabelPoint(0, -1),
            Normal = new LabelPoint(-1, 0)
        }, Label(3, -1, -1.4, 0.7) with
        {
            Along = new LabelPoint(0, -1),
            Normal = new LabelPoint(-1, 0),
            ChainId = 2,
            Sequence = 1
        }, ];
        var result = Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        AssertClear(result);
    }

    [Fact]
    public void InputOrderDoesNotChangeSparsePositions()
    {
        var labels = Enumerable.Range(0, 30).Select(i => Label(i, i * 100, 0, 10)).ToArray();
        var forward = Run(labels);
        var reverse = Run(labels.AsEnumerable().Reverse().ToArray());
        for (var i = 0; i < labels.Length; i++)
        {
            LabelCandidate? expected = forward.Placements[i];
            LabelCandidate? actual = reverse.Placements[labels.Length - i - 1];
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void InputOrderDoesNotChangeJointShortGeometry()
    {
        LayoutLabel[] labels =
        [
            Short(0, 0, 0, 0),
            Short(1, 0.7, 0, 1),
            Short(2, 1.4, 0, 2),
            Short(3, 2.1, 0, 3),
            Short(4, 2.8, 0, 4)
        ];
        LabelLayoutResult forward = Run(labels);
        LabelLayoutResult reverse = Run(labels.AsEnumerable().Reverse().ToArray());
        Assert.Equal(0, forward.UnresolvedCount);
        Assert.Equal(0, reverse.UnresolvedCount);
        for (int i = 0; i < labels.Length; i++)
        {
            Assert.Equal(forward.Placements[i]!.Position, reverse.Placements[labels.Length - i - 1]!.Position);
        }
    }

    [Fact]
    public void InputOrderDoesNotChangeTextKeyCandidateMap()
    {
        LayoutLabel[] forward =
        [
            Short(0, 0, 0, 0) with { ChainKey = "b" },
            Short(1, 0, 0, 0) with { Id = 1, ChainId = 1, ChainKey = "a" }
        ];
        LayoutLabel[] reverse =
        [
            Short(0, 0, 0, 0) with { ChainKey = "a" },
            Short(1, 0, 0, 0) with { Id = 1, ChainId = 1, ChainKey = "b" }
        ];
        Assert.Equal(TextKeyMap(Run(forward, TimeSpan.Zero)), TextKeyMap(Run(reverse, TimeSpan.Zero)));
        Assert.Equal(TextKeyMap(Run(forward)), TextKeyMap(Run(reverse)));
    }

    [Fact]
    public void UnresolvedOriginalGeometryBlocksOverlappingNeighbor()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.2, 0, 0.7)];
        IReadOnlyList<LabelBox> blocked = [new LabelBox(-50, -50, 50, 50)];
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = [blocked, []];
        LabelLayoutResult result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, result.UnresolvedCount);
        Assert.Null(result.Placements[0]);
        Assert.Null(result.Placements[1]);
    }

    [Fact]
    public void RecoveryFindsPlacementBeyondReserveRows()
    {
        LayoutLabel label = Label(0, 0, 0, 10) with { InnerAlongStep = 20 };
        IReadOnlyList<LabelCandidate> standard = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None));
        IReadOnlyList<LabelCandidate> recovery = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None), pinned: false, LabelSearchRange.Recovery);
        IReadOnlyList<LabelCandidate> wide = LabelCandidates.Build(label, new LabelRole(LabelKind.Fit, AlongEscape.None), pinned: false, LabelSearchRange.Wide);
        Assert.Equal(LabelLayoutConfig.ReserveRows, standard.Max(candidate => candidate.Row));
        Assert.Equal(LabelLayoutConfig.RecoveryRows, recovery.Max(candidate => candidate.Row));
        Assert.Equal(LabelLayoutConfig.RecoveryWideRows, wide.Max(candidate => candidate.Row));
        Assert.True(standard.Count <= LabelLayoutConfig.ExpandedCandidates);
        Assert.True(recovery.Count <= LabelLayoutConfig.RecoveryCandidates);
        Assert.True(wide.Count <= LabelLayoutConfig.RecoveryWideCandidates);
        Assert.Equal([LabelSearchRange.Standard, LabelSearchRange.Recovery, LabelSearchRange.Wide], LabelSearchRange.Stages);
    }

    [Fact]
    public void RecoveryFindsWhenStandardPoolHasNoSolution()
    {
        LayoutLabel terminal = RecoverableTerminal();
        IReadOnlyList<LabelCandidate> standard = LabelCandidates.Build(terminal, LabelClassifier.Classify([terminal])[0]);
        Assert.Equal(LabelLayoutConfig.PreferredRows, standard.Where(candidate => candidate.Phase != 0).Max(candidate => candidate.Row));
        LabelLayoutResult result = LabelBatchLayout.Run([terminal], [BlockedStandardTerminal(terminal)], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.True(result.Placements[0]!.Row > LabelLayoutConfig.PreferredRows, result.Placements[0]!.CandidateKey);
    }

    [Fact]
    public void SearchLimitStillRecoversWhenFartherRowIsClear()
    {
        LayoutLabel terminal = RecoverableTerminal();
        LabelLayoutResult result = LabelBatchLayout.Run([terminal], [BlockedStandardTerminal(terminal)], TimeSpan.Zero);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.True(result.Placements[0]!.Row > LabelLayoutConfig.PreferredRows || result.Placements[0]!.Step > LabelLayoutConfig.TerminalPhaseASteps);
        Assert.NotEqual(LabelSolveStatus.UnresolvedCandidateSet, Assert.Single(result.Plans).SearchStatus);
    }

    [Fact]
    public void RecoveryPlacesFarRowWithoutJoiningIndependentNeighbor()
    {
        LayoutLabel terminal = RecoverableTerminal() with { ChainKey = "t" };
        LayoutLabel neighbor = Label(1, 0, 5, 10) with { ChainId = 1, ChainKey = "n" };
        LabelLayoutResult result = LabelBatchLayout.Run([terminal, neighbor], [BlockedStandardTerminal(terminal), []], TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.NotNull(result.Placements[1]);
        Assert.True(result.Placements[0]!.Row > LabelLayoutConfig.PreferredRows, result.Placements[0]!.CandidateKey);
        Assert.Equal(2, result.Plans.Count);
        AssertClear(result);
    }

    [Fact]
    public void ExhaustedRecoveryLeavesComponentForStaffReset()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.7, 0, 0.7)];
        IReadOnlyList<LabelBox> blocked = [new LabelBox(-1000, -1000, 1000, 1000)];
        LabelLayoutResult result = LabelBatchLayout.Run(labels, [blocked, blocked], TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, result.UnresolvedCount);
        LabelComponentPlan plan = Assert.Single(result.Plans);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, plan.SearchStatus);
        Assert.All(plan.Chosen, candidate => Assert.Null(candidate));
    }

    [Fact]
    public void BlockedGroupRetainsDefaultsAsUnresolved()
    {
        LayoutLabel[] labels = [Label(0, 0, 0, 0.7), Label(1, 0.7, 0, 0.7), Label(2, 100, 0, 10)];
        IReadOnlyList<LabelBox> blocked = new[]
        {
            new LabelBox(-20, -20, 20, 20)
        };
        IReadOnlyList<IReadOnlyList<LabelBox>> obstacles = new[]
        {
            blocked,
            blocked,
            blocked
        };
        var result = LabelBatchLayout.Run(labels, obstacles, TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, result.UnresolvedCount);
        Assert.Null(result.Placements[0]);
        Assert.Null(result.Placements[1]);
        Assert.NotNull(result.Placements[2]);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, UnresolvedPlan(result).SearchStatus);
    }

    [Fact]
    public void OversizedSpatialQueriesAreCompleteAndUnique()
    {
        var index = new LabelSpatialIndex(1);
        index.Add(0, new LabelBox(-1000, -1000, 1000, 1000));
        index.Add(1, new LabelBox(0, 0, 2, 2));
        var hits = new List<int>();
        index.Visit(new LabelBox(0, 0, 3, 3), id =>
        {
            hits.Add(id);
            return true;
        });
        Assert.Equal(new[] { 0, 1 }, hits.OrderBy(id => id));
        hits.Clear();
        index.Visit(new LabelBox(-2000, -2000, 2000, 2000), id =>
        {
            hits.Add(id);
            return true;
        });
        Assert.Equal(new[] { 0, 1 }, hits.OrderBy(id => id));
    }

    private static LayoutLabel RecoverableTerminal()
    {
        var origin = new LabelPoint(0, 0);
        return new LayoutLabel(0, 0, 0, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, TerminalGap: 2);
    }

    private static LayoutLabel Label(int id, double x, double y, double length)
    {
        var origin = new LabelPoint(x, y);
        return new LayoutLabel(id, id, 0, length, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
    }

    private static LayoutLabel Short(int id, double x, double y, int sequence)
    {
        var origin = new LabelPoint(x, y);
        return new LayoutLabel(id, 0, sequence, 0.7, origin, origin, new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1);
    }

    private static List<LabelBox> BlockedStandardTerminal(LayoutLabel label)
    {
        double step = LabelCandidates.TerminalStep(label);
        var blocked = new List<LabelBox>();
        for (int k = 1; k <= LabelLayoutConfig.TerminalPhaseASteps; k++)
        {
            double along = k * step;
            blocked.Add(new LabelBox(-along - 1.4, -4.6, -along + 1.4, 4.6));
            blocked.Add(new LabelBox(along - 1.4, -4.6, along + 1.4, 4.6));
        }

        return blocked;
    }

    private static IReadOnlyList<IReadOnlyList<LabelBox>> EmptyObstacles(int count)
    {
        IReadOnlyList<LabelBox> empty = [];
        return Enumerable.Repeat(empty, count).ToArray();
    }

    private static IReadOnlyList<LabelCandidate> ClearPool(LayoutLabel label, LabelRole role, LabelSearchRange range, IReadOnlyList<LabelBox> obstacles)
    {
        IReadOnlyList<LabelCandidate> built = LabelCandidates.Build(label, role, range: range);
        var valid = new List<LabelCandidate>();
        for (int i = 0; i < built.Count; i++)
        {
            bool blocked = false;
            for (int j = 0; j < obstacles.Count; j++)
            {
                if (LabelGeometry.IntersectsObstacle(built[i], obstacles[j]))
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                valid.Add(built[i]);
            }
        }

        return valid;
    }

    private static LabelBox EnvelopeOf(IReadOnlyList<LabelCandidate> pool, LabelCandidate fallback)
    {
        LabelBox envelope = fallback.Envelope;
        for (int i = 0; i < pool.Count; i++)
        {
            envelope = envelope.Union(pool[i].Envelope);
        }

        return envelope;
    }

    private static bool PoolsBlock(LayoutLabel left, LayoutLabel right)
    {
        LabelRole[] roles = LabelClassifier.Classify([left, right]);
        IReadOnlyList<LabelCandidate> leftPool = LabelCandidates.Build(left, roles[0]);
        IReadOnlyList<LabelCandidate> rightPool = LabelCandidates.Build(right, roles[1]);
        LabelCandidate leftFallback = LabelCandidates.Default(left);
        LabelCandidate rightFallback = LabelCandidates.Default(right);
        for (int i = -1; i < leftPool.Count; i++)
        {
            LabelCandidate a = i < 0 ? leftFallback : leftPool[i];
            for (int j = -1; j < rightPool.Count; j++)
            {
                LabelCandidate b = j < 0 ? rightFallback : rightPool[j];
                if (LabelGeometry.Blocks(a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels) =>
        Run(labels, TimeSpan.FromMilliseconds(500));

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, TimeSpan budget) =>
        LabelBatchLayout.Run(labels, EmptyObstacles(labels.Count), budget);

    private static Dictionary<string, string> TextKeyMap(LabelLayoutResult result) =>
        result.Placements.Where(candidate => candidate is not null).ToDictionary(candidate => candidate!.TextKey, candidate => candidate!.CandidateKey, StringComparer.Ordinal);

    private static LabelComponentPlan UnresolvedPlan(LabelLayoutResult result) =>
        Assert.Single(result.Plans, plan => plan.Chosen.Any(candidate => candidate is null));

    private static LabelComponentPlan AppliedPlan(LabelLayoutResult result) =>
        Assert.Single(result.Plans, plan => plan.Chosen.All(candidate => candidate is not null));

    private static void AssertClear(LabelLayoutResult result)
    {
        for (var i = 0; i < result.Placements.Length; i++)
        {
            for (var j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Blocks(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }

    private static void AssertCanonicalOrder(IReadOnlyList<LayoutLabel> labels, LabelLayoutResult result)
    {
        for (int i = 0; i < labels.Count; i++)
        {
            for (int j = 0; j < labels.Count; j++)
            {
                if (labels[i].ChainId != labels[j].ChainId || labels[i].Sequence >= labels[j].Sequence)
                {
                    continue;
                }

                Assert.True(result.Placements[i]!.AlongCoordinate <= result.Placements[j]!.AlongCoordinate);
            }
        }
    }
}
