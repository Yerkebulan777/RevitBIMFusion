using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;
public sealed class LabelGroupSolverTests
{
    [Fact]
    public void SolveMovesEarlierLabelToMakeRoomForConstrainedNeighbor()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0), Candidate(4, 0, offset: 1)], [Candidate(0, 0)], ];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 1, 0 }, result.Choices);
    }

    [Fact]
    public void SolveKeepsStaffOnlyLongAndMovesShortInstead()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(0, 0), Candidate(4, 0, offset: 1)]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 0, 1 }, result.Choices);
    }

    [Fact]
    public void SolveZeroBudgetRetainsValidIncumbentWithoutClaimingOptimality()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0), Candidate(4, 0, offset: 2)]];
        int[] incumbent = [1];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, incumbent, TimeSpan.Zero, 100);
        incumbent[0] = 0;
        Assert.Equal(LabelSolveStatus.Feasible, result.Status);
        Assert.Equal(new[] { 1 }, result.Choices);
        Assert.Equal(0, result.VisitedNodes);
    }

    [Fact]
    public void SolveZeroBudgetRejectsConflictingIncumbentWithoutClaimingInfeasibility()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(0, 0), Candidate(4, 0)]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, [0, 0], TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.Limited, result.Status);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveNodeLimitBoundsSearchDeterministically()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(4, 0)]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, null, TimeSpan.FromSeconds(5), 1);
        Assert.Equal(LabelSolveStatus.Limited, result.Status);
        Assert.Equal(1, result.VisitedNodes);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveExhaustedSearchProvesInfeasibility()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(0, 0)]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Infeasible, result.Status);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveMatchesExhaustiveSearchForSmallDeterministicGroups()
    {
        var random = new Random(13471);
        for (int sample = 0; sample < 30; sample++)
        {
            var candidates = new IReadOnlyList<LabelCandidate>[4];
            for (int label = 0; label < candidates.Length; label++)
            {
                var choices = new LabelCandidate[4];
                for (int choice = 0; choice < choices.Length; choice++)
                {
                    choices[choice] = Candidate(random.Next(6), random.Next(3), random.Next(3)) with
                    {
                        MovedFit = random.Next(2),
                        AlongShift = random.Next(-3, 4)
                    };
                }

                candidates[label] = choices;
            }

            (double, int, double, double)? best = null;
            for (int combination = 0; combination < 256; combination++)
            {
                int[] choices = [combination & 3, (combination >> 2) & 3, (combination >> 4) & 3, (combination >> 6) & 3];
                if (!IsFeasible(candidates, choices))
                {
                    continue;
                }

                var cost = Cost(candidates, choices);
                if (best is null || cost.CompareTo(best.Value) < 0)
                {
                    best = cost;
                }
            }

            LabelSolveResult result = Solve(candidates);
            if (best is null)
            {
                Assert.Equal(LabelSolveStatus.Infeasible, result.Status);
                Assert.Empty(result.Choices);
            }
            else
            {
                Assert.Equal(LabelSolveStatus.Optimal, result.Status);
                Assert.True(IsFeasible(candidates, result.Choices));
                Assert.Equal(best.Value, Cost(candidates, result.Choices));
            }
        }
    }

    [Theory]
    [InlineData(-1, 1, 3, 1, true)]
    [InlineData(-1, 2, 3, 2, true)]
    [InlineData(-1, 3, 3, 3, false)]
    [InlineData(1, 1, 1, 1, true)]
    [InlineData(3, 3, 3, 3, false)]
    public void SegmentHitsBoxHandlesCrossingTangencyAndPointSegments(double startX, double startY, double endX, double endY, bool expected)
    {
        Assert.Equal(expected, LabelGeometry.SegmentHitsBox(new LabelPoint(startX, startY), new LabelPoint(endX, endY), new LabelBox(0, 0, 2, 2)));
    }

    [Fact]
    public void ConflictsAllowsOnlyIsolatedCommonLeaderOrigin()
    {
        LabelCandidate first = Leader(new LabelPoint(0, 0), new LabelPoint(2, 2), new LabelPoint(3, 2));
        LabelCandidate separate = Leader(new LabelPoint(0, 0), new LabelPoint(-2, 2), new LabelPoint(-3, 2));
        LabelCandidate overlapping = Leader(new LabelPoint(0, 0), new LabelPoint(1, 1), new LabelPoint(-1, 1));
        Assert.False(LabelGeometry.Conflicts(first, separate));
        Assert.True(LabelGeometry.Conflicts(first, overlapping));
    }

    [Fact]
    public void ConflictsDetectsShelfCrossingAnotherTextBox()
    {
        LabelCandidate leader = Leader(new LabelPoint(0, 0), new LabelPoint(0, 2), new LabelPoint(4, 2));
        LabelCandidate text = Candidate(2, 2);
        Assert.True(LabelGeometry.Conflicts(leader, text));
        Assert.True(LabelGeometry.IntersectsObstacle(leader, text.Box));
        Assert.True(LabelGeometry.Conflicts(text, leader));
    }

    [Fact]
    public void SegmentsIntersectIncludesCollinearOverlapsAndCrossings()
    {
        Assert.True(LabelGeometry.SegmentsIntersect(new LabelPoint(0, 0), new LabelPoint(3, 0), new LabelPoint(2, 0), new LabelPoint(4, 0)));
        Assert.True(LabelGeometry.SegmentsIntersect(new LabelPoint(0, 0), new LabelPoint(2, 2), new LabelPoint(0, 2), new LabelPoint(2, 0)));
        Assert.False(LabelGeometry.SegmentsIntersect(new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(2, 0), new LabelPoint(3, 0)));
    }

    private static LabelSolveResult Solve(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates) => LabelGroupSolver.Solve(candidates, null, TimeSpan.FromSeconds(5), 1_000_000);
    private static LabelCandidate Candidate(double x, double y, double offset = 0)
    {
        var position = new LabelPoint(x, y);
        return new LabelCandidate(position, new LabelBox(x - 0.2, y - 0.2, x + 0.2, y + 0.2), position, position, position, false, offset, 0, 0, 0);
    }

    private static LabelCandidate Leader(LabelPoint origin, LabelPoint elbow, LabelPoint end) => Candidate(end.X, end.Y) with
    {
        Origin = origin,
        Elbow = elbow,
        End = end,
        HasLeader = true
    };
    private static bool IsFeasible(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, int[] choices)
    {
        for (int label = 0; label < choices.Length; label++)
        {
            for (int previous = 0; previous < label; previous++)
            {
                if (LabelGeometry.Conflicts(candidates[label][choices[label]], candidates[previous][choices[previous]]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static (double, int, double, double) Cost(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, int[] choices)
    {
        double offset = 0;
        int moved = 0;
        double leader = 0;
        double shift = 0;
        for (int label = 0; label < choices.Length; label++)
        {
            LabelCandidate candidate = candidates[label][choices[label]];
            offset = Math.Max(offset, candidate.Offset);
            moved += candidate.MovedFit;
            leader += candidate.LeaderLength;
            shift += Math.Abs(candidate.AlongShift);
        }

        return (offset, moved, leader, shift);
    }
}
