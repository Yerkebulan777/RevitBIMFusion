using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

internal readonly record struct PlanKey(int U, int C, int H, int X, double M = 0, int D = 1) : IComparable<PlanKey>
{
    internal bool HasDepthViolation { get; init; }
    internal bool HasNewDuplicates { get; init; }

    internal bool IsClean => !HasDepthViolation && U == 0 && C == 0 && X == 0 && D == 1;

    public int CompareTo(PlanKey other) =>
        (other.U, other.C, other.X, D, other.M).CompareTo((U, C, X, other.D, M));

    internal bool DuplicatesNoWorseThan(PlanKey baseline) => !HasNewDuplicates && D >= baseline.D;

    internal bool PreservesBaseline(PlanKey baseline) => !HasDepthViolation && DuplicatesNoWorseThan(baseline) && U <= baseline.U && C <= baseline.C && X <= baseline.X && H == baseline.H;
}

internal sealed record PlanChain(int TraceId, double[] AxesMm, double RowPitchMm)
{
    internal double Score { get; init; }
}

internal readonly record struct PlanScreen(PlanKey Key, bool ExactGeometry);

internal sealed record PlanResult(int[] Choice, PlanKey Key, PlanKey Baseline, string Stop, int Simulations, int Screens, int Pruned = 0, int WinnerRank = -1);

internal readonly record struct PlanMeasure(bool Horizontal, long HostA, long AlongA, long HostB, long AlongB)
{
    public override string ToString() => $"{(Horizontal ? "H" : "V")} {HostA}@{AlongA}–{HostB}@{AlongB}";

    internal (long Along, long Host) A => (AlongA, HostA);

    internal (long Along, long Host) B => (AlongB, HostB);
}

internal static class PlanCoverage
{
    internal static HashSet<PlanMeasure> CollectMeasuredPairs(IEnumerable<ChainFact> kept)
    {
        var measures = new HashSet<PlanMeasure>();
        foreach (ChainFact fact in kept)
        {
            (long Along, long Host)[] faces = CollectOrderedSupports(fact);
            for (int k = 1; k < faces.Length; k++)
            {
                _ = measures.Add(new PlanMeasure(IsHorizontal(fact), faces[k - 1].Host, faces[k - 1].Along, faces[k].Host, faces[k].Along));
            }
        }

        return measures;
    }

    internal static string DescribeLostMeasure(PlanMeasure measure, IReadOnlyList<ChainFact> r0, IReadOnlyList<ChainFact> landed)
    {
        HashSet<int> owners = [.. r0.Where(fact => CollectMeasuredPairs([fact]).Contains(measure)).Select(static fact => fact.TraceId)];
        string before = string.Join(" ", owners.Select(static id => "#" + id).DefaultIfEmpty("none"));
        return $"{measure}: R0 {before}; fact: {DescribeSupportOwners(measure.A)}; {DescribeSupportOwners(measure.B)}";

        string DescribeSupportOwners((long Along, long Host) face)
        {
            string[] places = [.. landed
                .Where(fact => IsHorizontal(fact) == measure.Horizontal)
                .OrderBy(fact => !owners.Contains(fact.TraceId))
                .Select(fact => (fact.TraceId, Faces: CollectOrderedSupports(fact)))
                .Select(chain => (chain.TraceId, chain.Faces, Index: Array.IndexOf(chain.Faces, face)))
                .Where(static chain => chain.Index >= 0)
                .Take(3)
                .Select(static chain => $"#{chain.TraceId} [{FormatSupport(chain.Faces, chain.Index - 1)} | {FormatSupport(chain.Faces, chain.Index + 1)}]")];
            return FormatSupport([face], 0) + (places.Length == 0 ? " none" : " in " + string.Join(", ", places));
        }
    }

    private static string FormatSupport((long Along, long Host)[] faces, int index) =>
        index < 0 || index >= faces.Length ? "none" : $"{faces[index].Host}@{faces[index].Along}";

    private static bool IsHorizontal(ChainFact fact) => Math.Abs(fact.Dx) >= Math.Abs(fact.Dy);

    private static (long Along, long Host)[] CollectOrderedSupports(ChainFact fact) =>
        [.. fact.Witnesses
            .Select(static witness => ((long)Math.Round(witness.AlongMm), witness.HostId))
            .Distinct()
            .OrderBy(static face => face.Item1)
            .ThenBy(static face => face.HostId)];

    internal static PlanMeasure[] FindLostMeasures(HashSet<PlanMeasure> r0, HashSet<PlanMeasure> candidate) =>
        [.. r0.Where(measure => !candidate.Contains(measure))
            .OrderBy(static measure => !measure.Horizontal)
            .ThenBy(static measure => measure.AlongA)
            .ThenBy(static measure => measure.HostA)
            .ThenBy(static measure => measure.AlongB)];
}

internal static class PlanGroups
{
    internal static XyBox CreateZone(double dx, double dy, double alongMin, double alongMax, double perpMin, double perpMax)
    {
        double[] xs = [.. new[] { alongMin, alongMax }.SelectMany(a => new[] { perpMin, perpMax }.Select(p => (a * dx) - (p * dy)))];
        double[] ys = [.. new[] { alongMin, alongMax }.SelectMany(a => new[] { perpMin, perpMax }.Select(p => (a * dy) + (p * dx)))];
        return new XyBox(xs.Min(), ys.Min(), xs.Max(), ys.Max());
    }

}

internal static class PlanSearch
{
    private sealed record Move(int[] Choice, PlanKey Key, int Rank);

    private sealed class SearchState(Func<int[], PlanKey> simulate, Func<int[], PlanScreen> screen, int budget, Func<int[], int, PlanKey>? simulateLimited, Func<int[], int[], bool>? canMove)
    {
        private readonly Dictionary<string, PlanKey> _simulated = [];
        private readonly Dictionary<string, PlanScreen> _screened = [];

        internal int Simulations => _simulated.Count;
        internal int Screens { get; private set; }
        internal int Pruned { get; private set; }

        internal PlanKey? Simulate(int[] choice, int limit = int.MaxValue)
        {
            string id = string.Join(",", choice);
            if (_simulated.TryGetValue(id, out PlanKey known))
            {
                return known;
            }

            // Усечённый ключ кешируется под тем же id: U в нём — доказанная нижняя граница,
            // ключ отброшен как не обгоняющий best, а best по ходу поиска только улучшается.
            return _simulated.Count >= budget ? null
                : _simulated[id] = simulateLimited is null ? simulate(choice) : simulateLimited(choice, limit);
        }

        internal (Move? Winner, bool Budget) FindBestMove(
            IReadOnlyList<PlanChain> chains, int[] current, PlanKey baseline, PlanKey best, IEnumerable<int[]> choices)
        {
            var seen = new HashSet<string>();
            var candidates = new List<(int[] Choice, PlanScreen Screen)>();
            foreach (int[] choice in choices)
            {
                string id = string.Join(",", choice);
                if (choice.SequenceEqual(current) || !seen.Add(id) || canMove is not null && !canMove(current, choice))
                {
                    continue;
                }

                PlanScreen estimate = Screen(choice, id);
                if (estimate.Key.HasDepthViolation || estimate.ExactGeometry
                    && (estimate.Key.X > baseline.X || estimate.Key.H != baseline.H || !estimate.Key.DuplicatesNoWorseThan(baseline)))
                {
                    Pruned++;
                    continue;
                }

                candidates.Add((choice, estimate));
            }

            var tied = new List<Move>();
            bool exhausted = false;
            int rank = 0;
            foreach (var candidate in candidates.OrderByDescending(static move => move.Screen.Key))
            {
                if (Simulate(candidate.Choice, best.U) is not PlanKey key)
                {
                    exhausted = true;
                    break;
                }

                if (key.PreservesBaseline(baseline) && key.CompareTo(best) > 0)
                {
                    if (tied.Count == 0 || key.CompareTo(tied[0].Key) > 0)
                    {
                        tied.Clear();
                    }

                    if (tied.Count == 0 || key.CompareTo(tied[0].Key) == 0)
                    {
                        tied.Add(new Move(candidate.Choice, key, rank));
                    }
                }

                rank++;
            }

            return (exhausted ? null : SelectWinner(chains, current, tied), exhausted);
        }

        private PlanScreen Screen(int[] choice, string id)
        {
            if (!_screened.TryGetValue(id, out PlanScreen known))
            {
                known = screen(choice);
                _screened.Add(id, known);
                Screens++;
            }

            return known;
        }
    }

    internal static PlanResult FindBestAxisPositions(
        IReadOnlyList<PlanChain> chains,
        IReadOnlyList<(int A, int B)> pairs,
        Func<int[], PlanKey> simulate,
        Func<int[], PlanScreen> screen,
        int budget,
        int maxPasses,
        Func<int[], int, PlanKey>? simulateLimited = null,
        Func<int[], int[], bool>? canMove = null)
    {
        var search = new SearchState(simulate, screen, budget, simulateLimited, canMove);
        int[] current = new int[chains.Count];
        PlanKey baseline = search.Simulate(current) ?? default;
        PlanKey best = baseline;
        int winnerRank = -1;
        PlanResult Result(string stop) => new([.. current], best, baseline, stop,
            search.Simulations, search.Screens, search.Pruned, winnerRank);
        if (search.Simulations == 0)
        {
            return Result("unchecked");
        }

        // План, шаг «Оси построением»: U/C запускают поиск; M только сравнивает его допустимые ходы.
        if (baseline.U == 0 && baseline.C == 0)
        {
            return Result(baseline.IsClean ? "clean" : "no-text-conflict");
        }

        for (int pass = 0; pass < maxPasses; pass++)
        {
            var (winner, exhausted) = search.FindBestMove(chains, current, baseline, best, EnumerateMoves(chains, pairs, current));
            if (winner is not null)
            {
                current = winner.Choice;
                best = winner.Key;
                winnerRank = Math.Max(winnerRank, winner.Rank);
            }

            if (exhausted)
            {
                return Result("budget");
            }

            if (winner is null)
            {
                return Result("no-gain");
            }
        }

        return Result("passes");
    }

    private static Move? SelectWinner(IReadOnlyList<PlanChain> chains, int[] current, List<Move> tied)
    {
        if (tied.Count <= 1)
        {
            return tied.SingleOrDefault();
        }

        var moved = tied.Select(move => (Move: move, Chains: Enumerable.Range(0, chains.Count)
            .Where(i => move.Choice[i] != current[i]).ToArray())).ToArray();
        if (moved.Any(static move => move.Chains.Length != 1))
        {
            return null;
        }

        double worst = moved.Min(move => chains[move.Chains[0]].Score);
        var worstMoves = moved.Where(move => chains[move.Chains[0]].Score == worst
            || chains[move.Chains[0]].Score - worst < DimensionThresholds.DimLineScoreTieShare).ToArray();
        return worstMoves.Length == 1 ? worstMoves[0].Move : null;
    }

    private static IEnumerable<int[]> EnumerateMoves(
        IReadOnlyList<PlanChain> chains, IReadOnlyList<(int A, int B)> pairs, int[] current)
    {
        for (int i = 0; i < chains.Count; i++)
        {
            for (int axis = 0; axis < chains[i].AxesMm.Length; axis++)
            {
                if (axis != current[i])
                {
                    yield return WithAxisChoices(current, (i, axis));
                }
            }
        }

        foreach ((int a, int b) in pairs)
        {
            foreach (int[] choice in EnumeratePairMoves(chains, current, a, b))
            {
                yield return choice;
            }
        }
    }

    private static IEnumerable<int[]> EnumeratePairMoves(IReadOnlyList<PlanChain> chains, int[] current, int a, int b)
    {
        for (int axisA = 0; axisA < chains[a].AxesMm.Length; axisA++)
        {
            for (int axisB = 0; axisB < chains[b].AxesMm.Length; axisB++)
            {
                yield return WithAxisChoices(current, (a, axisA), (b, axisB));
            }
        }
    }

    private static int[] WithAxisChoices(int[] current, params (int Chain, int Axis)[] moves)
    {
        int[] choice = [.. current];
        foreach ((int chain, int axis) in moves)
        {
            choice[chain] = axis;
        }

        return choice;
    }

}
