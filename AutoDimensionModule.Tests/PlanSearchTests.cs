using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class PlanSearchTests
{
    private static PlanChain Chain(int traceId, params double[] axes) => new(traceId, axes, 100);

    private static PlanResult Run(
        PlanChain[] chains,
        Func<int[], PlanKey> simulate,
        (int, int)[]? pairs = null,
        int budget = 100,
        int maxPasses = 5,
        int trialMoves = 2,
        Func<int[], PlanKey>? screen = null) =>
        PlanSearch.Run(chains, pairs ?? [], simulate, screen ?? simulate, budget, maxPasses, trialMoves);

    [Fact]
    public void KeyIsLexicographic()
    {
        Assert.True(new PlanKey(U: 0, C: 0, H: 5, X: 3).CompareTo(new PlanKey(U: 2, C: 4, H: 5, X: 6)) > 0);
        Assert.True(new PlanKey(0, 0, 5, 0, S: 0.9, Q: 0.6).CompareTo(new PlanKey(0, 0, 5, 0, S: 0.4, Q: 0.9)) > 0);
        Assert.True(new PlanKey(0, 1, 5, 0).CompareTo(new PlanKey(1, 0, 5, 0)) > 0);
        Assert.True(new PlanKey(0, 0, 5, 0, M: 1).CompareTo(new PlanKey(0, 0, 5, 0, M: 2)) > 0);
        Assert.Equal(0, new PlanKey(1, 2, 3, 4).CompareTo(new PlanKey(1, 2, 3, 4)));
    }

    [Fact]
    public void PairTriesEveryAxisCombinationAndKeepsBaselineGuards()
    {
        PlanChain first = Chain(1, 0, 100, 200), second = Chain(2, 0, 100);
        var seen = new List<string>();
        PlanResult result = PlanSearch.Pair(first, second, [0, 0], choice =>
        {
            seen.Add(string.Join(",", choice));
            return choice switch
            {
                [2, 1] => new PlanKey(U: 1, C: 2, H: 5, X: 0),
                [1, 1] => new PlanKey(U: 0, C: 9, H: 5, X: 0),
                [1, 0] => new PlanKey(U: 0, C: 0, H: 4, X: 0),
                _ => new PlanKey(U: 3, C: 3, H: 5, X: 0),
            };
        }, budget: 100);

        Assert.Equal(6, seen.Count);
        Assert.Equal([2, 1], result.Choice);
        Assert.Equal("pair-gain", result.Stop);
        Assert.Equal([0, 0], PlanSearch.Pair(first, second, [0, 0], static _ => new PlanKey(1, 1, 5, 0), budget: 100).Choice);
        Assert.Equal(3, PlanSearch.Pair(first, second, [0, 0], static _ => new PlanKey(1, 1, 5, 0), budget: 3).Simulations);
    }

    [Fact]
    public void FarChainsAreSeparateGroupsAndCornerIsOne()
    {
        XyBox horizontal = PlanGroups.Zone(1, 0, 0, 1000, 0, 300);
        XyBox vertical = PlanGroups.Zone(0, 1, 0, 1000, -300, 0);
        XyBox far = PlanGroups.Zone(1, 0, 0, 1000, 5000, 5300);

        Assert.Equal(new XyBox(0, 0, 300, 1000), vertical);
        int[][] groups = PlanGroups.Build([far, horizontal, vertical]);
        Assert.Equal([[0], [1, 2]], groups);
    }

    [Fact]
    public void LargeGroupIsSplitIntoConnectedPiecesWithNeighborContext()
    {
        XyBox[] zones = [.. Enumerable.Range(0, 5).Select(static i => new XyBox(i * 10, 0, (i * 10) + 12, 5))];
        int[] group = [0, 1, 2, 3, 4];

        int[][] pieces = PlanGroups.Split(group, zones, max: 2);

        Assert.Equal([[0, 1], [2, 3], [4]], pieces);
        Assert.Equal([2], PlanGroups.Context(pieces[0], zones, group));
        Assert.Equal([1, 4], PlanGroups.Context(pieces[1], zones, group));
        Assert.Equal([group], PlanGroups.Split(group, zones, max: 5));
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
    public void BudgetAndPassLimitStopSearch()
    {
        PlanChain[] chains = [Chain(1, 0, 100, 200, 300)];
        static PlanKey Simulate(int[] c) => new(0, 3 - c[0], 1, 0);

        PlanResult budget = Run(chains, Simulate, budget: 1);
        PlanResult passes = Run(chains, Simulate, maxPasses: 1);

        Assert.Equal("budget", budget.Stop);
        Assert.Equal([0], budget.Choice);
        Assert.Equal("passes", passes.Stop);
        Assert.Equal([3], passes.Choice);
    }

    [Fact]
    public void BudgetStopMidTrialsKeepsBestCheckedMove()
    {
        PlanChain[] chains = [Chain(1, 0, 100, 200, 300)];
        static PlanKey Simulate(int[] c) => new(0, 3 - c[0], 1, 0);

        PlanResult result = Run(chains, Simulate, budget: 2, trialMoves: 3);

        Assert.Equal("budget", result.Stop);
        Assert.Equal([3], result.Choice);
        Assert.Equal(0, result.Key.C);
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
        PlanResult result = Run([Chain(1, 0, 100)], choice => choice[0] == 0 ? new PlanKey(1, 0, 3, 0) : new PlanKey(0, 0, 3, 1, S: 1));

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
    public void ScreenDecidesWhichMovesAreSimulated()
    {
        var simulated = new List<int>();
        PlanKey Simulate(int[] c)
        {
            simulated.Add(c[0]);
            return new PlanKey(0, c[0] == 0 ? 5 : 5 - c[0], 1, 0);
        }

        PlanResult result = Run([Chain(1, 0, 100, 200, 300, 400)], Simulate, trialMoves: 1, screen: c => new PlanKey(0, c[0] == 2 ? 0 : 9, 1, 0));

        Assert.Equal([2], result.Choice);
        Assert.DoesNotContain(4, simulated);
        Assert.Equal(simulated.Count, result.Simulations);
        Assert.True(result.Screens >= 4);
    }

    [Fact]
    public void MoveWorseInXOrOtherCoverageIsNotSimulated()
    {
        var simulated = new List<int>();
        PlanKey Key(int[] c) => new(U: c[0] == 0 ? 3 : 0, C: 0, H: c[0] == 2 ? 4 : 5, X: c[0] == 1 ? 1 : 0);
        PlanResult result = Run([Chain(1, 0, 100, 200, 300)], c => { simulated.Add(c[0]); return Key(c); }, trialMoves: int.MaxValue, screen: Key);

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
}
