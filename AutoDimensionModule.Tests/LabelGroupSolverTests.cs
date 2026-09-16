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
        Assert.Equal(LabelSolveStatus.FeasibleTimeLimited, result.Status);
        Assert.Equal(new[] { 1 }, result.Choices);
        Assert.Equal(0, result.VisitedNodes);
        Assert.NotEqual(8, result.ProvenObjectivePrefix);
        Assert.False(result.PreferencesUnproven);
    }

    [Fact]
    public void SolveZeroBudgetRejectsConflictingIncumbentWithoutClaimingImpossibility()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(0, 0), Candidate(4, 0)]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, [0, 0], TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.UnresolvedTimeLimit, result.Status);
        Assert.Empty(result.Choices);
        Assert.False(result.PreferencesUnproven);
    }

    [Fact]
    public void SolveNodeLimitBoundsSearchDeterministically()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(4, 0)]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, null, TimeSpan.FromSeconds(5), 1);
        Assert.Equal(LabelSolveStatus.UnresolvedResourceLimit, result.Status);
        Assert.Equal(1, result.VisitedNodes);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveExhaustedSearchProvesEmptyCandidateSet()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], [Candidate(0, 0)]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, result.Status);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveEmptyPoolIsUnresolvedCandidateSet()
    {
        IReadOnlyList<LabelCandidate>[] candidates = [[Candidate(0, 0)], []];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, result.Status);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveOversizedGroupIsInvalidInput()
    {
        var candidates = new IReadOnlyList<LabelCandidate>[25];
        for (int i = 0; i < candidates.Length; i++)
        {
            candidates[i] = [Candidate(i * 4, 0)];
        }

        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.InvalidInput, result.Status);
        Assert.Empty(result.Choices);
    }

    [Fact]
    public void SolveTwentyFourShortsKeepsCanonicalOrder()
    {
        var candidates = new IReadOnlyList<LabelCandidate>[24];
        for (int i = 0; i < candidates.Length; i++)
        {
            LabelCandidate ordered = Candidate(i * 4, 0) with { ChainId = 1, Sequence = i, AlongCoordinate = i * 4, TextKey = $"{i}", CandidateKey = "keep" };
            LabelCandidate swapped = Candidate((23 - i) * 4, 8) with { ChainId = 1, Sequence = i, AlongCoordinate = (23 - i) * 4, TextKey = $"{i}", CandidateKey = "swap" };
            candidates[i] = [ordered, swapped];
        }

        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.All(result.Choices, choice => Assert.Equal(0, choice));
        for (int i = 1; i < result.Choices.Length; i++)
        {
            Assert.True(candidates[i - 1][result.Choices[i - 1]].AlongCoordinate <= candidates[i][result.Choices[i]].AlongCoordinate);
        }
    }

    [Fact]
    public void SolvePrefersPreferredSideOverPhaseA()
    {
        LabelCandidate innerPreferred = Candidate(0, 4, offset: 2) with
        {
            Side = 1,
            Kind = LabelKind.InnerShort,
            TextKey = "inner",
            CandidateKey = "preferred"
        };
        LabelCandidate innerOpposite = Candidate(0, -4, offset: 2) with
        {
            Side = -1,
            Kind = LabelKind.InnerShort,
            TextKey = "inner",
            CandidateKey = "opposite"
        };
        LabelCandidate terminalA = Candidate(0, 4, offset: 0) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 0,
            Step = 1,
            TextKey = "terminal",
            CandidateKey = "A"
        };
        LabelCandidate terminalB = Candidate(8, 4, offset: 3) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 1,
            Step = 0,
            TextKey = "terminal",
            CandidateKey = "B"
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[innerPreferred, innerOpposite], [terminalA, terminalB]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 0, 1 }, result.Choices);
        Assert.Equal(8, result.ProvenObjectivePrefix);
        Assert.False(result.PreferencesUnproven);
    }

    [Fact]
    public void SolveTimeoutWithReserveMarksPreferencesUnproven()
    {
        LabelCandidate preferred = Candidate(0, 4, offset: 2) with
        {
            Side = 1,
            Kind = LabelKind.InnerShort
        };
        LabelCandidate opposite = Candidate(0, -4, offset: 1) with
        {
            Side = -1,
            Kind = LabelKind.InnerShort
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[preferred, opposite]];
        int[] incumbent = [1];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, incumbent, TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.FeasibleTimeLimited, result.Status);
        Assert.Equal(new[] { 1 }, result.Choices);
        Assert.True(result.PreferencesUnproven);
        Assert.Equal(0, result.ProvenObjectivePrefix);
        Assert.Contains("OppositeSide", result.UnprovenReason);
    }

    [Fact]
    public void SolveTimeoutAfterPreferredAndPhaseADoesNotMarkPreferencesUnproven()
    {
        LabelCandidate preferred = Candidate(0, 4, offset: 2) with
        {
            Side = 1,
            Kind = LabelKind.InnerShort
        };
        LabelCandidate opposite = Candidate(0, -4, offset: 1) with
        {
            Side = -1,
            Kind = LabelKind.InnerShort
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[preferred, opposite]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, [0], TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.FeasibleTimeLimited, result.Status);
        Assert.Equal(new[] { 0 }, result.Choices);
        Assert.False(result.PreferencesUnproven);
        Assert.True(result.ProvenObjectivePrefix >= 2);
        Assert.Equal(string.Empty, result.UnprovenReason);
    }

    [Fact]
    public void SolveTimeoutWithPhaseBMarksPreferencesUnproven()
    {
        LabelCandidate phaseA = Candidate(0, 0) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 0,
            Step = 1,
            Side = 1
        };
        LabelCandidate phaseB = Candidate(8, 4, offset: 3) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 1,
            Step = 0,
            Side = 1
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[phaseA, phaseB]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, [1], TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.FeasibleTimeLimited, result.Status);
        Assert.Equal(new[] { 1 }, result.Choices);
        Assert.True(result.PreferencesUnproven);
        Assert.True(result.ProvenObjectivePrefix < 2);
        Assert.Contains("PhaseB", result.UnprovenReason);
    }

    [Fact]
    public void SolveProvenPhaseAImpossibleAllowsPhaseBWithoutPreferencesUnproven()
    {
        LabelCandidate phaseA = Candidate(0, 0) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 0,
            Step = 1,
            Side = 1,
            TextKey = "t"
        };
        LabelCandidate phaseB = Candidate(8, 4, offset: 3) with
        {
            Kind = LabelKind.TerminalShort,
            Phase = 1,
            Step = 0,
            Side = 1,
            TextKey = "t"
        };
        LabelCandidate blocker = Candidate(0, 0) with
        {
            Kind = LabelKind.Fit,
            Side = 1,
            TextKey = "b"
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[phaseA, phaseB], [blocker]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 1, 0 }, result.Choices);
        Assert.False(result.PreferencesUnproven);
        Assert.Equal(8, result.ProvenObjectivePrefix);
    }

    [Fact]
    public void SolveTimeoutWithOnlyOppositeInPoolDoesNotMarkUnproven()
    {
        LabelCandidate opposite = Candidate(0, -4, offset: 1) with
        {
            Side = -1,
            Kind = LabelKind.InnerShort
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[opposite]];
        LabelSolveResult result = LabelGroupSolver.Solve(candidates, [0], TimeSpan.Zero, 100);
        Assert.Equal(LabelSolveStatus.FeasibleTimeLimited, result.Status);
        Assert.False(result.PreferencesUnproven);
        Assert.True(result.ProvenObjectivePrefix >= 1);
    }

    [Fact]
    public void SolveKeepsLexicographicallySmallerCandidateKey()
    {
        LabelCandidate worse = Candidate(0, 0) with
        {
            TextKey = "a",
            CandidateKey = "b"
        };
        LabelCandidate better = Candidate(4, 0) with
        {
            TextKey = "a",
            CandidateKey = "a"
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[worse, better]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 1 }, result.Choices);
    }

    [Fact]
    public void SolvePrefersSharedShortGroupRow()
    {
        LabelCandidate firstRow1 = Candidate(0, 4) with
        {
            Kind = LabelKind.InnerShort,
            ChainId = 1,
            Sequence = 0,
            Row = 1,
            TextKey = "0"
        };
        LabelCandidate firstRow2 = Candidate(0, 8) with
        {
            Kind = LabelKind.InnerShort,
            ChainId = 1,
            Sequence = 0,
            Row = 2,
            TextKey = "0"
        };
        LabelCandidate secondRow1 = Candidate(8, 4) with
        {
            Kind = LabelKind.InnerShort,
            ChainId = 1,
            Sequence = 1,
            Row = 1,
            TextKey = "1"
        };
        LabelCandidate secondRow2 = Candidate(8, 8) with
        {
            Kind = LabelKind.InnerShort,
            ChainId = 1,
            Sequence = 1,
            Row = 2,
            TextKey = "1"
        };
        IReadOnlyList<LabelCandidate>[] candidates = [[firstRow1, firstRow2], [secondRow1, secondRow2]];
        LabelSolveResult result = Solve(candidates);
        Assert.Equal(LabelSolveStatus.Optimal, result.Status);
        Assert.Equal(new[] { 0, 0 }, result.Choices);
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

            (int, int, int, double, int, double, double, int, string)? best = null;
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
                Assert.Equal(LabelSolveStatus.UnresolvedCandidateSet, result.Status);
                Assert.Empty(result.Choices);
            }
            else
            {
                Assert.Equal(LabelSolveStatus.Optimal, result.Status);
                Assert.True(IsFeasible(candidates, result.Choices));
                Assert.Equal(best.Value, Cost(candidates, result.Choices));
                Assert.Equal(8, result.ProvenObjectivePrefix);
                Assert.False(result.PreferencesUnproven);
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

    private static (int Opposite, int PhaseB, int Moved, double Offset, int StepA, double Leader, double Shift, int Rows, string Key) Cost(IReadOnlyList<IReadOnlyList<LabelCandidate>> candidates, int[] choices)
    {
        int opposite = 0;
        int phaseB = 0;
        int moved = 0;
        double offset = 0;
        int stepA = 0;
        double leader = 0;
        double shift = 0;
        var items = new (int Chain, int Sequence, LabelKind Kind, int Row)[choices.Length];
        var pairs = new (string Text, string Candidate)[choices.Length];
        for (int label = 0; label < choices.Length; label++)
        {
            LabelCandidate candidate = candidates[label][choices[label]];
            if (candidate.Side < 0)
            {
                opposite++;
            }

            bool terminal = candidate.Kind == LabelKind.TerminalShort;
            if (terminal && candidate.Phase != 0)
            {
                phaseB++;
            }

            if (terminal && candidate.Phase == 0)
            {
                stepA += candidate.Step;
            }

            moved += candidate.MovedFit;
            offset = Math.Max(offset, candidate.Offset);
            leader += candidate.LeaderLength;
            shift += Math.Abs(candidate.AlongShift);
            items[label] = (candidate.ChainId, candidate.Sequence, candidate.Kind, candidate.Row);
            pairs[label] = (candidate.TextKey, candidate.CandidateKey);
        }

        Array.Sort(items, (left, right) =>
        {
            int chain = left.Chain.CompareTo(right.Chain);
            return chain != 0 ? chain : left.Sequence.CompareTo(right.Sequence);
        });
        int rows = 0;
        int index = 0;
        while (index < items.Length)
        {
            if (items[index].Kind == LabelKind.Fit)
            {
                index++;
                continue;
            }

            int chain = items[index].Chain;
            int start = index;
            while (index < items.Length && items[index].Chain == chain && items[index].Kind != LabelKind.Fit)
            {
                index++;
            }

            int unique = 0;
            for (int i = start; i < index; i++)
            {
                bool seen = false;
                for (int previous = start; previous < i; previous++)
                {
                    if (items[previous].Row == items[i].Row)
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    unique++;
                }
            }

            rows += unique;
        }

        Array.Sort(pairs, (left, right) => string.CompareOrdinal(left.Text, right.Text));
        var keys = new string[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            keys[i] = pairs[i].Candidate;
        }

        return (opposite, phaseB, moved, offset, stepA, leader, shift, rows, string.Join("\n", keys));
    }
}
