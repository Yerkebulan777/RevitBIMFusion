using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

internal readonly record struct PlanKey(int U, int C, int H, int X, double M = 0, int D = 1) : IComparable<PlanKey>
{
    internal bool HasDepthViolation { get; init; }
    internal bool HasNewDuplicates { get; init; }
    // Подписи, решённые соседним текстом или рядом: сдвиг своей линии проверяется раньше и при равных U/C/X/D важнее M.
    internal int R { get; init; }

    internal bool IsClean => !HasDepthViolation && U == 0 && C == 0 && X == 0 && D == 1;

    public int CompareTo(PlanKey other) =>
        (other.U, other.C, other.X, D, other.R, other.M).CompareTo((U, C, X, other.D, R, M));

    // Duplicate faces rank 1 when there are none and -1 otherwise; every D of a key or a measurement comes from here.
    internal static int DuplicateRank(int duplicateFaces) => duplicateFaces == 0 ? 1 : -1;

    internal bool DuplicatesNoWorseThan(PlanKey baseline) => !HasNewDuplicates && D >= baseline.D;

    internal bool PreservesBaseline(PlanKey baseline) => !HasDepthViolation && DuplicatesNoWorseThan(baseline) && U <= baseline.U && C <= baseline.C && X <= baseline.X && H == baseline.H;

    // Final collinear merge (stage 14) stays only if this key keeps the view baseline and is no worse than the selected axes.
    internal bool AcceptsFinalMerge(PlanKey viewBefore, PlanKey selected) => PreservesBaseline(viewBefore) && CompareTo(selected) >= 0;
}

internal sealed record PlanChain(int TraceId, double[] AxesMm, double RowPitchMm)
{
    internal double Score { get; init; }
    internal int ShiftPriority { get; init; }
}

internal readonly record struct PlanScreen(PlanKey Key, bool ExactGeometry);

// Chains двигают свою линию; Collisions — пары цепочек с коллизией текст-текст, стены и колонны в них не входят.
internal sealed record PlanFocus(int[] Chains, (int A, int B)[] Collisions)
{
    internal static readonly PlanFocus Empty = new([], []);
}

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

internal static class PlanSearch
{
    private sealed record Move(int[] Choice, PlanKey Key, int Rank);

    private sealed class SearchState(Func<int[], PlanKey> simulate, Func<int[], PlanScreen> screen, int budget, Func<int[], int, PlanKey>? simulateLimited, Func<int[], int[], bool>? canMove, int chainCount, int chainProbeLimit)
    {
        private readonly Dictionary<string, PlanKey> _simulated = [];
        private readonly Dictionary<string, PlanScreen> _screened = [];
        // Пробы цепочки: новые оценённые варианты, двигающие её линию. У каждой цепочки свой одинаковый лимит.
        private readonly int[] _probes = new int[chainCount];

        internal int Simulations => _simulated.Count;
        // Был ли в последнем вызове FindBestMove вариант, отклонённый лимитом проб.
        internal bool ProbeBlockedLastMove { get; private set; }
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
            ProbeBlockedLastMove = false;
            var seen = new HashSet<string>();
            var candidates = new List<(int[] Choice, PlanScreen Screen)>();
            foreach (int[] choice in choices)
            {
                string id = string.Join(",", choice);
                if (choice.SequenceEqual(current) || !seen.Add(id) || canMove is not null && !canMove(current, choice))
                {
                    continue;
                }

                if (ProbeBlocked(current, choice, id))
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
            foreach (var candidate in OrderByEstimateThenProbes(candidates, current))
            {
                string candidateId = string.Join(",", candidate.Choice);
                bool fresh = !_simulated.ContainsKey(candidateId);
                if (ProbeBlocked(current, candidate.Choice, candidateId))
                {
                    continue;
                }

                if (Simulate(candidate.Choice, best.U) is not PlanKey key)
                {
                    exhausted = true;
                    break;
                }

                if (fresh)
                {
                    foreach (int i in MovedChains(current, candidate.Choice))
                    {
                        _probes[i]++;
                    }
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

        // При равной оценке первой идёт цепочка с меньшим числом проб; счётчики читаются заново после каждого выбора, лимит расходуется поровну.
        private IEnumerable<(int[] Choice, PlanScreen Screen)> OrderByEstimateThenProbes(List<(int[] Choice, PlanScreen Screen)> candidates, int[] current)
        {
            foreach (var group in candidates.GroupBy(static move => move.Screen.Key).OrderByDescending(static group => group.Key))
            {
                List<(int[] Choice, PlanScreen Screen)> rest = [.. group];
                while (rest.Count > 0)
                {
                    int pick = 0;
                    int fewest = int.MaxValue;
                    for (int i = 0; i < rest.Count; i++)
                    {
                        int probes = 0;
                        for (int chain = 0; chain < current.Length; chain++)
                        {
                            if (current[chain] != rest[i].Choice[chain])
                            {
                                probes = Math.Max(probes, _probes[chain]);
                            }
                        }
                        if (probes < fewest)
                        {
                            (pick, fewest) = (i, probes);
                        }
                    }

                    yield return rest[pick];
                    rest.RemoveAt(pick);
                }
            }
        }

        // Новый (не из кеша) вариант запрещён, если лимит проб исчерпан у любой из двигаемых цепочек.
        private bool ProbeBlocked(int[] current, int[] choice, string id)
        {
            if (_simulated.ContainsKey(id) || !MovedChains(current, choice).Any(i => _probes[i] >= chainProbeLimit))
            {
                return false;
            }

            ProbeBlockedLastMove = true;
            return true;
        }

        private static IEnumerable<int> MovedChains(int[] current, int[] choice) =>
            Enumerable.Range(0, choice.Length).Where(i => choice[i] != current[i]);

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
        Func<int[], int, PlanKey>? simulateLimited = null,
        Func<int[], int[], bool>? canMove = null,
        Func<int[], PlanFocus>? focus = null,
        int chainProbeLimit = int.MaxValue)
    {
        var search = new SearchState(simulate, screen, budget, simulateLimited, canMove, chains.Count, chainProbeLimit);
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

        while (true)
        {
            PlanFocus? problems = focus?.Invoke(current);
            // Одиночные ходы проблемных линий и парные ходы по текстовым коллизиям оцениваются вместе: линия соседа часто лежит вне проблемного набора.
            var (winner, exhausted) = search.FindBestMove(chains, current, baseline, best, problems is null
                ? EnumerateMoves(chains, pairs, current)
                : EnumerateChainMoves(chains, problems.Chains, current)
                    .Concat(problems.Collisions.SelectMany(pair => EnumeratePairMoves(chains, current, pair.A, pair.B))));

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
                return Result(search.ProbeBlockedLastMove ? "probes" : "no-gain");
            }
        }
    }

    private static Move? SelectWinner(IReadOnlyList<PlanChain> chains, int[] current, List<Move> tied)
    {
        if (tied.Count <= 1)
        {
            return tied.Count == 1 ? tied[0] : null;
        }

        var moved = new (Move Move, int Chain)[tied.Count];
        for (int m = 0; m < tied.Count; m++)
        {
            Move move = tied[m];
            int changedChain = -1;
            int changeCount = 0;
            for (int i = 0; i < chains.Count; i++)
            {
                if (move.Choice[i] != current[i])
                {
                    changedChain = i;
                    changeCount++;
                }
            }

            if (changeCount != 1)
            {
                return null;
            }

            moved[m] = (move, changedChain);
        }

        // Mirrored axes of one chain tie on |shift|; the up/left side is enumerated first.
        int firstChain = moved[0].Chain;
        bool allSameChain = true;
        for (int i = 1; i < moved.Length; i++)
        {
            if (moved[i].Chain != firstChain)
            {
                allSameChain = false;
                break;
            }
        }

        if (allSameChain)
        {
            int bestChoice = int.MaxValue;
            Move? bestMove = null;
            for (int i = 0; i < moved.Length; i++)
            {
                int choice = moved[i].Move.Choice[firstChain];
                if (choice < bestChoice)
                {
                    bestChoice = choice;
                    bestMove = moved[i].Move;
                }
            }

            return bestMove;
        }

        return SelectWinnerAcrossChains(chains, moved);
    }

    private static Move? SelectWinnerAcrossChains(IReadOnlyList<PlanChain> chains, (Move Move, int Chain)[] moved)
    {
        double worst = double.MaxValue;
        for (int i = 0; i < moved.Length; i++)
        {
            double score = chains[moved[i].Chain].Score;
            if (score < worst)
            {
                worst = score;
            }
        }

        var worstMoves = new List<(Move Move, int Chain)>(moved.Length);
        int lowestPriority = int.MaxValue;
        for (int i = 0; i < moved.Length; i++)
        {
            double score = chains[moved[i].Chain].Score;
            if (score == worst || score - worst < DimensionThresholds.DimLineScoreTieShare)
            {
                worstMoves.Add(moved[i]);
                int priority = chains[moved[i].Chain].ShiftPriority;
                if (priority < lowestPriority)
                {
                    lowestPriority = priority;
                }
            }
        }

        Move? candidate = null;
        int candidateCount = 0;
        for (int i = 0; i < worstMoves.Count; i++)
        {
            if (chains[worstMoves[i].Chain].ShiftPriority == lowestPriority)
            {
                candidate = worstMoves[i].Move;
                candidateCount++;
            }
        }

        return candidateCount == 1 ? candidate : null;
    }

    private static IEnumerable<int[]> EnumerateMoves(
        IReadOnlyList<PlanChain> chains, IReadOnlyList<(int A, int B)> pairs, int[] current)
    {
        foreach (int[] choice in EnumerateChainMoves(chains, Enumerable.Range(0, chains.Count), current))
        {
            yield return choice;
        }

        foreach ((int a, int b) in pairs)
        {
            foreach (int[] choice in EnumeratePairMoves(chains, current, a, b))
            {
                yield return choice;
            }
        }
    }

    private static IEnumerable<int[]> EnumerateChainMoves(IReadOnlyList<PlanChain> chains, IEnumerable<int> moved, int[] current)
    {
        foreach (int i in moved)
        {
            for (int axis = 0; axis < chains[i].AxesMm.Length; axis++)
            {
                if (axis != current[i])
                {
                    yield return WithAxisChoices(current, (i, axis));
                }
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
