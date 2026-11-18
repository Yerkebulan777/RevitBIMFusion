using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("Ledger score thresholds")]
public class PlanSearchTests
{
    private static PlanChain Chain(int traceId, params double[] axes) => new(traceId, axes, 100);

    private static PlanResult Run(
        PlanChain[] chains,
        Func<int[], PlanKey> simulate,
        (int, int)[]? pairs = null,
        int budget = 100,
        Func<int[], PlanScreen>? screen = null) =>
        PlanSearch.FindBestAxisPositions(chains, pairs ?? [], simulate, screen ?? (choice => new PlanScreen(simulate(choice), false)), budget);

    [Fact]
    public void SearchDoesNotSimulateMovesRejectedByClearance()
    {
        var simulated = new List<string>();
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250), Chain(2, 0, 250)], [(0, 1)],
            choice => { simulated.Add(string.Join(",", choice)); return new PlanKey(choice[0] == 0 ? 2 : 0, 0, 1, 0); },
            _ => default, 100, canMove: (_, next) => next[0] == 0);
        Assert.DoesNotContain(simulated, state => state.StartsWith("1,", StringComparison.Ordinal));
        Assert.Equal(0, result.Choice[0]);
        Assert.Contains("0,0", simulated);
    }
    // Placement revert rule: viewBefore is the whole-view baseline, selected is the key of the axes chosen before the final merge.
    private static readonly PlanKey ViewBefore = new(U: 2, C: 1, H: 5, X: 1);

    [Fact]
    public void FinalMergeIsKeptWhenItBeatsTheSelectedAxes()
    {
        PlanKey selected = new(U: 1, C: 1, H: 5, X: 1, M: 4);
        Assert.True(new PlanKey(U: 0, C: 1, H: 5, X: 1, M: 9).AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void FinalMergeIsKeptWhenItTiesTheSelectedAxes()
    {
        PlanKey selected = new(U: 1, C: 1, H: 5, X: 1, M: 4);
        Assert.True(selected.AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void FinalMergeIsRevertedWhenOnlyTheShiftCostIsWorse()
    {
        PlanKey selected = new(U: 1, C: 1, H: 5, X: 1, M: 4);
        Assert.False(new PlanKey(U: 1, C: 1, H: 5, X: 1, M: 4.5).AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void FinalMergeIsRevertedWhenItLosesARetainedMeasurement()
    {
        PlanKey selected = new(U: 1, C: 1, H: 5, X: 1);
        Assert.False(new PlanKey(U: 0, C: 0, H: 4, X: 0).AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void FinalMergeIsRevertedWhenItIsBetterThanSelectedButWorseThanTheViewBaseline()
    {
        PlanKey selected = new(U: 3, C: 1, H: 5, X: 1);
        Assert.False(new PlanKey(U: 2, C: 2, H: 5, X: 1).AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void FinalMergeIsRevertedOnDepthViolationOrNewDuplicates()
    {
        PlanKey selected = new(U: 1, C: 1, H: 5, X: 1);
        PlanKey better = new(U: 0, C: 0, H: 5, X: 0);
        Assert.False((better with { HasDepthViolation = true }).AcceptsFinalMerge(ViewBefore, selected));
        Assert.False((better with { HasNewDuplicates = true }).AcceptsFinalMerge(ViewBefore, selected));
    }

    [Fact]
    public void KeyIsLexicographic()
    {
        Assert.True(new PlanKey(U: 0, C: 0, H: 5, X: 3).CompareTo(new PlanKey(U: 2, C: 4, H: 5, X: 6)) > 0);
        Assert.True(new PlanKey(0, 1, 5, 0).CompareTo(new PlanKey(1, 0, 5, 0)) > 0);
        Assert.True(new PlanKey(0, 0, 5, 0, M: 1).CompareTo(new PlanKey(0, 0, 5, 0, M: 2)) > 0);
        Assert.Equal(0, new PlanKey(1, 2, 3, 4).CompareTo(new PlanKey(1, 2, 3, 4)));
    }

    [Fact]
    public void PairTriesEveryAxisCombinationAndKeepsBaselineGuards()
    {
        PlanChain first = Chain(1, 0, 100, 200), second = Chain(2, 0, 100);
        var seen = new List<string>();
        PlanResult result = Run([first, second], choice =>
        {
            seen.Add(string.Join(",", choice));
            return choice switch
            {
                [2, 1] => new PlanKey(U: 1, C: 2, H: 5, X: 0),
                [1, 1] => new PlanKey(U: 0, C: 9, H: 5, X: 0),
                [1, 0] => new PlanKey(U: 0, C: 0, H: 4, X: 0),
                _ => new PlanKey(U: 3, C: 3, H: 5, X: 0),
            };
        }, pairs: [(0, 1)], screen: _ => default);

        Assert.Equal(6, seen.Count);
        Assert.Equal([2, 1], result.Choice);
        Assert.Equal("no-gain", result.Stop);
        Assert.Equal([0, 0], Run([first, second], static _ => new PlanKey(1, 1, 5, 0), pairs: [(0, 1)]).Choice);
        Assert.Equal(3, Run([first, second], static _ => new PlanKey(1, 1, 5, 0), pairs: [(0, 1)], budget: 3).Simulations);
    }

    [Fact]
    public void FocusMovesProblemLineAndTextPairsTogether()
    {
        var simulated = new List<string>();
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250), Chain(2, 0, 250), Chain(3, 0, 250)], [],
            choice => { simulated.Add(string.Join(",", choice)); return new PlanKey(choice is [1, 0, 0] ? 0 : 1, 0, 1, 0); },
            _ => default, 100, focus: current => current[0] == 0 ? new PlanFocus([0], [(0, 1)]) : PlanFocus.Empty);
        Assert.Equal([1, 0, 0], result.Choice);
        Assert.Equal(["0,0,0", "1,0,0", "0,1,0", "1,1,0"], simulated);
        Assert.DoesNotContain(simulated, static state => state.EndsWith(",1", StringComparison.Ordinal));
    }

    [Fact]
    public void FocusFindsPairMoveThatNoSingleLineSolves()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250), Chain(2, 0, 250), Chain(3, 0, 250)], [],
            choice => new PlanKey(choice is [1, 1, 0] ? 0 : 1, 0, 1, 0),
            _ => default, 100, focus: _ => new PlanFocus([0], [(0, 1)]));
        Assert.Equal([1, 1, 0], result.Choice);
    }

    [Fact]
    public void ObstacleProblemNeverMovesAnotherLine()
    {
        var simulated = new List<string>();
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250), Chain(2, 0, 250)], [],
            choice => { simulated.Add(string.Join(",", choice)); return new PlanKey(1, 0, 1, 0); },
            _ => default, 100, focus: _ => new PlanFocus([0], []));
        Assert.Equal("no-gain", result.Stop);
        Assert.Equal(["0,0", "1,0"], simulated);
    }

    [Fact]
    public void LineFirstDebtOutranksDisplacement()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250, -250)], [],
            choice => choice[0] switch
            {
                1 => new PlanKey(0, 0, 1, 0) { R = 1 },
                2 => new PlanKey(0, 0, 1, 0, M: 5),
                _ => new PlanKey(1, 0, 1, 0),
            },
            _ => default, 100, focus: _ => new PlanFocus([0], []));
        Assert.Equal([2], result.Choice);
    }

    [Fact]
    public void EveryChainHasTheSameProbeLimit()
    {
        PlanChain[] chains = [Chain(1, 0, 10, 20, 30, 40), Chain(2, 0, 10, 20, 30, 40)];
        var moved = new int[2];
        PlanResult result = PlanSearch.FindBestAxisPositions(chains, [],
            choice => { moved[0] += choice[0] != 0 ? 1 : 0; moved[1] += choice[1] != 0 ? 1 : 0; return new PlanKey(1, 0, 1, 0); },
            _ => default, 1000, focus: _ => new PlanFocus([0, 1], []), chainProbeLimit: 2);
        // Базовый план не расходует пробы; каждая линия получает не больше двух новых вариантов, и ни одна не остаётся без проб.
        Assert.Equal("probes", result.Stop);
        Assert.Equal(2, moved[0]);
        Assert.Equal(2, moved[1]);
    }

    [Fact]
    public void PairMoveFitsTheProbeLimitOfBothChains()
    {
        PlanChain[] chains = [Chain(1, 0, 10), Chain(2, 0, 10)];
        PlanResult result = PlanSearch.FindBestAxisPositions(chains, [],
            static choice => new PlanKey(choice is [1, 1] ? 0 : 1, 0, 1, 0),
            _ => default, 1000, focus: _ => new PlanFocus([], [(0, 1)]), chainProbeLimit: 2);
        Assert.Equal([1, 1], result.Choice);
    }

    [Fact]
    public void EqualEstimatesAlternateBetweenChainsByTheirProbeCounts()
    {
        var order = new List<string>();
        _ = PlanSearch.FindBestAxisPositions([Chain(1, 0, 10, 20), Chain(2, 0, 10)], [],
            choice => { order.Add(string.Join(",", choice)); return new PlanKey(1, 0, 1, 0); },
            _ => default, 100, focus: _ => new PlanFocus([0, 1], []), chainProbeLimit: 5);
        // Первая линия получила пробу, значит следующей идёт вторая, и только потом снова первая.
        Assert.Equal(["0,0", "1,0", "0,1", "2,0"], order);
    }

    [Fact]
    public void CachedVariantCostsNoProbeAndKeepsTheStopReason()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 10)], [],
            static choice => new PlanKey(choice[0] == 1 ? 0 : 1, 0, 1, 0), _ => default, 100,
            focus: _ => new PlanFocus([0], []), chainProbeLimit: 1);
        // Вариант [0] уже оценён как базовый: возврат к нему не тратит пробу, лимит не блокирует поиск.
        Assert.Equal([1], result.Choice);
        Assert.Equal("no-gain", result.Stop);
    }

    [Fact]
    public void PairMoveIsBlockedWhenOneChainHasSpentItsProbes()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 10), Chain(2, 0, 10)], [],
            static choice => new PlanKey(choice is [1, 1] ? 0 : 1, 0, 1, 0), _ => default, 100,
            focus: _ => new PlanFocus([], [(0, 1)]), chainProbeLimit: 1);
        Assert.Equal([0, 0], result.Choice);
        Assert.Equal("probes", result.Stop);
    }

    [Fact]
    public void NoProbeLimitDoesNotChangeStopReason()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 10)], [],
            static _ => new PlanKey(1, 0, 1, 0), _ => default, 100, focus: _ => new PlanFocus([0], []));
        Assert.Equal("no-gain", result.Stop);
    }

    [Fact]
    public void LineFirstDebtAloneDoesNotStartSearch()
    {
        PlanResult result = PlanSearch.FindBestAxisPositions([Chain(1, 0, 250)], [],
            static _ => new PlanKey(0, 0, 1, 0) { R = 3 }, _ => default, 100, focus: _ => new PlanFocus([0], []));
        Assert.Equal(1, result.Simulations);
    }

    [Fact]
    public void CleanBaselineIsSkipped()
    {
        PlanResult result = Run([Chain(1, 0, 100)], static _ => new PlanKey(0, 0, 3, 0));

        Assert.Equal("clean", result.Stop);
        Assert.Equal(1, result.Simulations);
    }

    [Fact]
    public void NoImprovementKeepsBaseline()
    {
        PlanResult result = Run([Chain(1, 0, 100, -100)], choice => new PlanKey(0, choice[0] == 0 ? 1 : 2, 3, 0));

        Assert.Equal("no-gain", result.Stop);
        Assert.Equal([0], result.Choice);
        Assert.Equal(result.Baseline, result.Key);
    }

    [Fact]
    public void PairMoveSolvesWhatSingleMovesCannot()
    {
        PlanChain[] chains = [Chain(1, 0, 100, -100), Chain(2, 0, 100, -100)];
        static PlanKey Simulate(int[] c) => new(0, c is [1, 2] ? 0 : c is [0, 0] ? 1 : 2, 6, 0);

        PlanResult singles = Run(chains, Simulate);
        PlanResult withPairs = Run(chains, Simulate, pairs: [(0, 1)]);

        Assert.Equal("no-gain", singles.Stop);
        Assert.Equal([0, 0], singles.Choice);
        Assert.Equal([1, 2], withPairs.Choice);
        Assert.Equal(0, withPairs.Key.C);
    }

    [Fact]
    public void BudgetStopsSearch()
    {
        PlanChain[] chains = [Chain(1, 0, 100, 200, 300)];
        static PlanKey Simulate(int[] c) => new(0, 3 - c[0], 1, 0);

        PlanResult budget = Run(chains, Simulate, budget: 1);
        PlanResult unlimited = Run(chains, Simulate);

        Assert.Equal("budget", budget.Stop);
        Assert.Equal([0], budget.Choice);
        Assert.Equal("no-gain", unlimited.Stop);
        Assert.Equal([3], unlimited.Choice);
    }

    [Fact]
    public void BudgetStopMidTrialsKeepsTheLastFullyComparedPlan()
    {
        PlanChain[] chains = [Chain(1, 0, 100, 200, 300)];
        static PlanKey Simulate(int[] c) => new(0, 3 - c[0], 1, 0);

        PlanResult result = Run(chains, Simulate, budget: 2);

        Assert.Equal("budget", result.Stop);
        Assert.Equal([0], result.Choice);
        Assert.Equal(3, result.Key.C);
    }

    [Fact]
    public void ZeroBudgetIsUncheckedNotClean()
    {
        PlanChain[] chains = [Chain(1, 0, 100)];

        PlanResult result = Run(chains, static c => new(0, 1, 1, 0), budget: 0);

        Assert.Equal("unchecked", result.Stop);
        Assert.Equal([0], result.Choice);
        Assert.Equal(0, result.Simulations);
    }

    [Fact]
    public void MoveThatWorsensXAgainstBaselineIsRejected()
    {
        PlanResult result = Run([Chain(1, 0, 100)], choice => choice[0] == 0 ? new PlanKey(1, 0, 3, 0) : new PlanKey(0, 0, 3, 1));

        Assert.Equal([0], result.Choice);
        Assert.Equal("no-gain", result.Stop);
    }

    [Fact]
    public void CoverageChangeIsRejected()
    {
        PlanResult result = Run([Chain(1, 0, 100)], choice => choice[0] == 0 ? new PlanKey(1, 0, 3, 0) : new PlanKey(0, 0, 2, 0));

        Assert.Equal([0], result.Choice);
    }

    [Fact]
    public void ScreenOrdersWhichMoveIsSimulatedFirst()
    {
        var simulated = new List<int>();
        PlanKey Simulate(int[] c)
        {
            simulated.Add(c[0]);
            return new PlanKey(0, c[0] == 0 ? 5 : 5 - c[0], 1, 0);
        }

        PlanResult result = Run([Chain(1, 0, 100, 200, 300, 400)], Simulate, screen: c => new PlanScreen(new PlanKey(0, c[0] == 2 ? 0 : 9, 1, 0), false));

        Assert.Equal(2, simulated[1]);
        Assert.Equal([4], result.Choice);
        Assert.Equal(simulated.Count, result.Simulations);
        Assert.True(result.Screens >= 4);
    }

    [Fact]
    public void MoveWorseInXOrOtherCoverageIsNotSimulated()
    {
        var simulated = new List<int>();
        PlanKey Key(int[] c) => new(U: c[0] == 0 ? 3 : 0, C: 0, H: c[0] == 2 ? 4 : 5, X: c[0] == 1 ? 1 : 0);
        PlanResult result = Run([Chain(1, 0, 100, 200, 300)], c => { simulated.Add(c[0]); return Key(c); }, screen: c => new PlanScreen(Key(c), true));

        Assert.Equal([3], result.Choice);
        Assert.DoesNotContain(1, simulated);
        Assert.DoesNotContain(2, simulated);
        Assert.Equal(4, result.Pruned);
        Assert.Equal(0, result.WinnerRank);
    }

    [Fact]
    public void RepeatedChoiceIsNotSimulatedTwice()
    {
        int calls = 0;
        PlanResult result = Run([Chain(1, 0, 100), Chain(2, 0, 100)], c => { calls++; return new PlanKey(0, 1, 2, 0); }, pairs: [(0, 1)], screen: static _ => default);

        Assert.Equal(calls, result.Simulations);
        Assert.InRange(calls, 1, 4);
    }

    [Fact]
    public void ExistingDuplicateDoesNotBlockReadabilityImprovement()
    {
        PlanResult result = Run([Chain(1, 0, 100)],
            choice => new PlanKey(choice[0] == 0 ? 1 : 0, 0, 2, 0, D: -1));
        Assert.Equal([1], result.Choice);
        Assert.False(new PlanKey(0, 0, 2, 0, D: -1).IsClean);
        Assert.True(new PlanKey(0, 0, 2, 0, D: 1).CompareTo(new PlanKey(0, 0, 2, 0, D: -1)) > 0);
    }

    [Fact]
    public void ExactCoverageIsAGuardAndDoesNotRankOtherwiseEqualKeys()
    {
        Assert.Equal(0, new PlanKey(1, 2, 3, 4).CompareTo(new PlanKey(1, 2, 9, 4)));
        Assert.False(new PlanKey(1, 2, 3, 4).PreservesBaseline(new PlanKey(1, 2, 9, 4)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualMovesPreferTheWorseScoringLineIndependentOfInputOrder(bool reverse)
    {
        PlanChain[] original = [Chain(1, 0, 100) with { Score = 1 }, Chain(2, 0, 100) with { Score = 5 }];
        PlanChain[] chains = reverse ? [.. original.AsEnumerable().Reverse()] : original;
        PlanKey Simulate(int[] choice) => new(0, choice.Count(axis => axis != 0) == 1 ? 0 : 1, 2, 0, M: 1);
        PlanResult result = Run(chains, Simulate);
        Assert.Equal([1], chains.Where((_, i) => result.Choice[i] != 0).Select(chain => chain.TraceId));
    }

    [Theory]
    [InlineData(5.00, 5.02)]
    [InlineData(5.02, 5.00)]
    public void EqualMoveScoresWithinToleranceLeaveBothLinesInPlace(double first, double second)
    {
        PlanChain[] chains = [Chain(1, 0, 100) with { Score = first }, Chain(2, 0, 100) with { Score = second }];
        PlanResult result = Run(chains, choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 2, 0, M: 1));
        Assert.Equal([0, 0], result.Choice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualMovesKeepPreferredDirectionInPlace(bool reverse)
    {
        PlanChain[] original = [Chain(1, 0, 100) with { Score = 5, ShiftPriority = 1 }, Chain(2, 0, 100) with { Score = 5, ShiftPriority = -1 }];
        PlanChain[] chains = reverse ? [.. original.AsEnumerable().Reverse()] : original;
        PlanResult result = Run(chains, choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 2, 0, M: 1));
        Assert.Equal([2], chains.Where((_, i) => result.Choice[i] != 0).Select(chain => chain.TraceId));
    }
    [Fact]
    public void DifferentScoresTakePriorityOverDirection()
    {
        PlanChain[] chains = [Chain(1, 0, 100) with { Score = 1, ShiftPriority = 1 }, Chain(2, 0, 100) with { Score = 5, ShiftPriority = -1 }];
        PlanResult result = Run(chains, choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 2, 0, M: 1));
        Assert.Equal([1], chains.Where((_, i) => result.Choice[i] != 0).Select(chain => chain.TraceId));
    }
    [Fact]
    public void MirroredAxesOfOneLineTakeTheForwardSide()
    {
        PlanResult result = Run([Chain(1, 0, 100, -100)],
            choice => new PlanKey(0, choice[0] == 0 ? 1 : 0, 2, 0, M: choice[0] == 0 ? 0 : 1));
        Assert.Equal([1], result.Choice);
    }

    [Fact]
    public void HeuristicGeometryCannotPruneAValidFullEvaluation()
    {
        PlanResult result = Run([Chain(1, 0, 100)],
            choice => new PlanKey(0, choice[0] == 0 ? 1 : 0, 2, 0),
            screen: _ => new PlanScreen(new PlanKey(0, 0, 0, 100, D: -1), false));
        Assert.Equal([1], result.Choice);
        Assert.Equal(0, result.Pruned);
    }

    [Fact]
    public void ExactDuplicateScreenRejectsWithoutFullLayout()
    {
        int simulations = 0;
        PlanResult result = Run([Chain(1, 0, 100)],
            _ => { simulations++; return new PlanKey(1, 0, 2, 0); },
            screen: _ => new PlanScreen(new PlanKey(0, 0, 2, 0, D: -1), true));
        Assert.Equal(1, simulations);
        Assert.Equal(1, result.Pruned);
        Assert.Equal([0], result.Choice);
    }

    [Fact]
    public void ExactScreenWithNewDuplicateIsPrunedEvenWhenBaselineHasDuplicates()
    {
        int simulations = 0;
        PlanResult result = Run([Chain(1, 0, 100)],
            _ => { simulations++; return new PlanKey(1, 0, 2, 0, D: -1); },
            screen: _ => new PlanScreen(new PlanKey(0, 0, 2, 0, D: -1) { HasNewDuplicates = true }, true));
        Assert.Equal(1, simulations);
        Assert.Equal(1, result.Pruned);
        Assert.Equal([0], result.Choice);
    }

    [Fact]
    public void ExactScreenWithOnlyExistingDuplicatesIsNotPruned()
    {
        PlanResult result = Run([Chain(1, 0, 100)],
            choice => new PlanKey(choice[0] == 0 ? 1 : 0, 0, 2, 0, D: -1),
            screen: choice => new PlanScreen(new PlanKey(choice[0] == 0 ? 1 : 0, 0, 2, 0, D: -1), true));
        Assert.Equal(0, result.Pruned);
        Assert.Equal([1], result.Choice);
    }

    [Fact]
    public void EqualMoveScoreGroupIsAnchoredAtTheWorstScoreInEveryPermutation()
    {
        PlanChain[] original =
            [Chain(1, 0, 100) with { Score = 5.00 }, Chain(2, 0, 100) with { Score = 5.02 }, Chain(3, 0, 100) with { Score = 5.04 }];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            PlanChain[] chains = [.. permutation.Select(i => original[i])];
            PlanResult result = Run(chains, choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 3, 0, M: 1));
            Assert.Equal([0, 0, 0], result.Choice);
        }
    }

    [Fact]
    public void SameLineAlternativesPreferLowerTotalShiftBeforeAnyGeneratedOrder()
    {
        PlanResult result = Run([Chain(1, 0, 300, 100)],
            choice => new PlanKey(0, choice[0] == 0 ? 1 : 0, 2, 0, M: choice[0] == 1 ? 3 : 1));
        Assert.Equal([2], result.Choice);
    }

    [Fact]
    public void ZeroTieToleranceStillRecognizesExactScoreTiesInEveryStage()
    {
        double previous = DimensionThresholds.DimLineScoreTieShare;
        try
        {
            DimensionThresholds.DimLineScoreTieShare = 0;
            int[] bands = OppositePass.GetScoreBands([5, 5], i => [1 - i]);
            Assert.Equal([0, 0], bands);
            var line = new AutoDimensionModule.Models.DimLine(Autodesk.Revit.DB.XYZ.BasisX, Autodesk.Revit.DB.XYZ.BasisY, 0, 10, 0, []);
            DuplicateLineFilter.Candidate[] candidates = [new([1], ["a", "b"], 5, 1, line), new([1], ["a", "b"], 5, 2, line)];
            Assert.All(DuplicateLineFilter.SelectSurvivingLines(candidates), decision => Assert.Null(decision.Removal));
            PlanResult result = Run([Chain(1, 0, 100) with { Score = 5 }, Chain(2, 0, 100) with { Score = 5 }],
                choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 2, 0, M: 1));
            Assert.Equal([0, 0], result.Choice);
        }
        finally
        {
            DimensionThresholds.DimLineScoreTieShare = previous;
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BudgetExhaustionCannotChooseAnUnfinishedTieByInputOrder(bool reverse)
    {
        PlanChain[] original = [Chain(1, 0, 100) with { Score = 1 }, Chain(2, 0, 100) with { Score = 5 }];
        PlanChain[] chains = reverse ? [.. original.AsEnumerable().Reverse()] : original;
        PlanResult result = Run(chains, choice => new PlanKey(0, choice.Any(axis => axis != 0) ? 0 : 1, 2, 0, M: 1), budget: 2);
        Assert.Equal("budget", result.Stop);
        Assert.Equal([0, 0], result.Choice);
        Assert.Equal(result.Baseline, result.Key);
    }

    [Fact]
    public void BudgetExhaustionKeepsAnEarlierFullyComparedAcceptedPass()
    {
        PlanKey Simulate(int[] choice) => new(0, choice is [1, 1] ? 0 : choice is [1, 0] ? 1 : 2, 2, 0);
        PlanResult result = Run([Chain(1, 0, 100), Chain(2, 0, 100)], Simulate, budget: 3);
        Assert.Equal("budget", result.Stop);
        Assert.Equal([1, 0], result.Choice);
        Assert.Equal(1, result.Key.C);
    }

    [Fact]
    public void PairBudgetExhaustionKeepsItsFullyCheckedBaseline()
    {
        PlanResult result = Run([Chain(1, 0, 100), Chain(2, 0, 100)],
            choice => new PlanKey(0, choice is [0, 0] ? 2 : 0, 2, 0), pairs: [(0, 1)], budget: 2);
        Assert.Equal("budget", result.Stop);
        Assert.Equal([0, 0], result.Choice);
        Assert.Equal(result.Baseline, result.Key);
    }
    [Fact]
    public void SuppliedPairsTryEveryAxisCombinationWithinTheGlobalSearch()
    {
        PlanResult result = Run([Chain(1, 0, 100, 200, 300), Chain(2, 0, 100, 200, 300)],
            choice => new PlanKey(0, choice is [3, 3] ? 0 : choice is [0, 0] ? 1 : 2, 2, 0),
            pairs: [(0, 1)]);
        Assert.Equal([3, 3], result.Choice);
    }
    [Fact]
    public void CleanReadabilityDoesNotStartANewSearchOnlyToReduceDisplacement()
    {
        PlanResult result = Run([Chain(1, 0, 100)],
            choice => new PlanKey(0, 0, 2, 0, M: choice[0] == 0 ? 5 : 1));
        Assert.Equal([0], result.Choice);
        Assert.Equal(5, result.Key.M);
        Assert.Equal("clean", result.Stop);
        Assert.Equal(1, result.Simulations);
    }
    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    [InlineData(1, -1)]
    public void ReadableViewsWithOtherQualityProblemsAreVerifiedWithoutStartingTextSearch(int crossings, int duplicates)
    {
        PlanResult result = Run([Chain(1, 0, 100)],
            choice => new PlanKey(0, 0, 2, choice[0] == 0 ? crossings : 0, M: 5, D: choice[0] == 0 ? duplicates : 1));
        Assert.Equal([0], result.Choice);
        Assert.Equal("no-text-conflict", result.Stop);
        Assert.Equal(crossings, result.Key.X);
        Assert.Equal(duplicates, result.Key.D);
        Assert.Equal(1, result.Simulations);
    }
}
