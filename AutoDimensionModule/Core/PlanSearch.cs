using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

internal readonly record struct PlanKey(int U, int C, int H, int X, double S = 1, double Q = 0, double M = 0) : IComparable<PlanKey>
{
    internal bool IsClean => U == 0 && C == 0 && X == 0 && S >= 1;

    public int CompareTo(PlanKey other) =>
        (other.U, other.C, H, other.X, S, Q, other.M).CompareTo((U, C, other.H, X, other.S, other.Q, M));

    internal bool Keeps(PlanKey baseline) => U <= baseline.U && C <= baseline.C && X <= baseline.X && H == baseline.H;
}

internal sealed record PlanChain(int TraceId, double[] AxesMm, double RowPitchMm);

internal sealed record PlanResult(int[] Choice, PlanKey Key, PlanKey Baseline, string Stop, int Simulations, int Screens, int Pruned = 0, int WinnerRank = -1);

internal readonly record struct PlanMeasure(bool Horizontal, long HostA, long AlongA, long HostB, long AlongB)
{
    public override string ToString() => $"{(Horizontal ? "H" : "V")} {HostA}@{AlongA}–{HostB}@{AlongB}";

    internal (long Along, long Host) A => (AlongA, HostA);

    internal (long Along, long Host) B => (AlongB, HostB);
}

internal static class PlanCoverage
{
    internal static HashSet<PlanMeasure> Measures(IEnumerable<ChainFact> kept)
    {
        var measures = new HashSet<PlanMeasure>();
        foreach (ChainFact fact in kept)
        {
            (long Along, long Host)[] faces = Faces(fact);
            for (int k = 1; k < faces.Length; k++)
            {
                _ = measures.Add(new PlanMeasure(IsHorizontal(fact), faces[k - 1].Host, faces[k - 1].Along, faces[k].Host, faces[k].Along));
            }
        }

        return measures;
    }

    internal static string Explain(PlanMeasure measure, IReadOnlyList<ChainFact> r0, IReadOnlyList<ChainFact> landed)
    {
        HashSet<int> owners = [.. r0.Where(fact => Measures([fact]).Contains(measure)).Select(static fact => fact.TraceId)];
        string before = string.Join(" ", owners.Select(static id => "#" + id).DefaultIfEmpty("—"));
        return $"{measure}: R0 {before}; факт: {Where(measure.A)}; {Where(measure.B)}";

        string Where((long Along, long Host) face)
        {
            string[] places = [.. landed
                .Where(fact => IsHorizontal(fact) == measure.Horizontal)
                .OrderBy(fact => !owners.Contains(fact.TraceId))
                .Select(fact => (fact.TraceId, Faces: Faces(fact)))
                .Select(chain => (chain.TraceId, chain.Faces, Index: Array.IndexOf(chain.Faces, face)))
                .Where(static chain => chain.Index >= 0)
                .Take(3)
                .Select(static chain => $"#{chain.TraceId} [{Name(chain.Faces, chain.Index - 1)} | {Name(chain.Faces, chain.Index + 1)}]")];
            return Name([face], 0) + (places.Length == 0 ? " нет" : " в " + string.Join(", ", places));
        }
    }

    private static string Name((long Along, long Host)[] faces, int index) =>
        index < 0 || index >= faces.Length ? "—" : $"{faces[index].Host}@{faces[index].Along}";

    private static bool IsHorizontal(ChainFact fact) => Math.Abs(fact.Dx) >= Math.Abs(fact.Dy);

    private static (long Along, long Host)[] Faces(ChainFact fact) =>
        [.. fact.Witnesses
            .Select(static witness => ((long)Math.Round(witness.AlongMm), witness.HostId))
            .Distinct()
            .OrderBy(static face => face.Item1)
            .ThenBy(static face => face.HostId)];

    internal static PlanMeasure[] Lost(HashSet<PlanMeasure> r0, HashSet<PlanMeasure> candidate) =>
        [.. r0.Where(measure => !candidate.Contains(measure))
            .OrderBy(static measure => !measure.Horizontal)
            .ThenBy(static measure => measure.AlongA)
            .ThenBy(static measure => measure.HostA)
            .ThenBy(static measure => measure.AlongB)];
}

internal static class PlanGroups
{
    internal static XyBox Zone(double dx, double dy, double alongMin, double alongMax, double perpMin, double perpMax)
    {
        double[] xs = [.. new[] { alongMin, alongMax }.SelectMany(a => new[] { perpMin, perpMax }.Select(p => (a * dx) - (p * dy)))];
        double[] ys = [.. new[] { alongMin, alongMax }.SelectMany(a => new[] { perpMin, perpMax }.Select(p => (a * dy) + (p * dx)))];
        return new XyBox(xs.Min(), ys.Min(), xs.Max(), ys.Max());
    }

    internal static int[][] Build(IReadOnlyList<XyBox> zones)
    {
        int[] parent = [.. Enumerable.Range(0, zones.Count)];
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);
        for (int i = 0; i < zones.Count; i++)
        {
            for (int j = i + 1; j < zones.Count; j++)
            {
                if (zones[i].Overlaps(zones[j]))
                {
                    parent[Math.Max(Root(i), Root(j))] = Math.Min(Root(i), Root(j));
                }
            }
        }

        return [.. Enumerable.Range(0, zones.Count).GroupBy(Root).OrderBy(static g => g.Key).Select(static g => g.ToArray())];
    }

    internal static int[][] Split(int[] group, IReadOnlyList<XyBox> zones, int max)
    {
        if (group.Length <= max)
        {
            return [group];
        }

        var left = new SortedSet<int>(group);
        var pieces = new List<int[]>();
        while (left.Count > 0)
        {
            var piece = new List<int>();
            var queue = new Queue<int>([left.Min]);
            _ = left.Remove(left.Min);
            while (queue.Count > 0 && piece.Count < max)
            {
                int current = queue.Dequeue();
                piece.Add(current);
                foreach (int next in left.Where(next => zones[current].Overlaps(zones[next])).ToArray())
                {
                    _ = left.Remove(next);
                    queue.Enqueue(next);
                }
            }

            left.UnionWith(queue);
            piece.Sort();
            pieces.Add([.. piece]);
        }

        return [.. pieces];
    }

    internal static int[] Context(int[] piece, IReadOnlyList<XyBox> zones, int[] group)
    {
        var inside = new HashSet<int>(piece);
        return [.. group.Where(other => !inside.Contains(other) && piece.Any(i => zones[i].Overlaps(zones[other])))];
    }
}

internal static class PlanSearch
{
    private const double SameAxisMm = 1;

    internal static PlanResult Run(
        IReadOnlyList<PlanChain> chains,
        IReadOnlyList<(int A, int B)> pairs,
        Func<int[], PlanKey> simulate,
        Func<int[], PlanKey> screen,
        int budget,
        int maxPasses,
        int trialMoves,
        int[]? stack = null)
    {
        var simulated = new Dictionary<string, PlanKey>();
        int screens = 0, pruned = 0, winnerRank = -1;
        int[] current = new int[chains.Count];
        PlanKey? Simulate(int[] choice)
        {
            string id = string.Join(",", choice);
            if (simulated.TryGetValue(id, out PlanKey known))
            {
                return known;
            }

            if (simulated.Count >= budget)
            {
                return null;
            }

            return simulated[id] = simulate(choice);
        }

        PlanKey baseline = Simulate(current) ?? default;
        PlanKey best = baseline;
        PlanResult Done(string stop) => new([.. current], best, baseline, stop, simulated.Count, screens, pruned, winnerRank);
        if (simulated.Count == 0)
        {
            return Done("unchecked");
        }

        if (baseline.IsClean)
        {
            return Done("clean");
        }

        bool Accept(int[] choice, PlanKey key) =>
            key.Keeps(baseline) && (key.CompareTo(best) > 0 || (key.CompareTo(best) == 0 && Shift(chains, choice) < Shift(chains, current)));

        if (stack is not null && Simulate(stack) is PlanKey stacked && Accept(stack, stacked))
        {
            current = [.. stack];
            best = stacked;
        }

        for (int pass = 0; pass < maxPasses; pass++)
        {
            bool moved = false;
            for (int i = 0; i < chains.Count; i++)
            {
                IEnumerable<int[]> moves = Enumerable.Range(0, chains[i].AxesMm.Length)
                    .Where(axis => axis != current[i])
                    .Select(axis => With(current, (i, axis)));
                if (Try(moves) is { } stop)
                {
                    return Done(stop);
                }
            }

            foreach ((int a, int b) in pairs)
            {
                if (Try(PairMoves(chains, current, a, b)) is { } stop)
                {
                    return Done(stop);
                }
            }

            if (!moved)
            {
                return Done("no-gain");
            }

            string? Try(IEnumerable<int[]> candidates)
            {
                var screened = candidates.Select(choice => (Choice: choice, Key: screen(choice))).ToList();
                screens += screened.Count;
                var allowed = screened.Where(move => move.Key.X <= baseline.X && move.Key.H == baseline.H).ToList();
                pruned += screened.Count - allowed.Count;
                List<int[]> trials = [.. allowed
                    .OrderByDescending(static move => move.Key)
                    .Take(trialMoves)
                    .Select(static move => move.Choice)];
                int[]? winner = null;
                int rank = -1;
                PlanKey winnerKey = best;
                string? stop = null;
                for (int t = 0; t < trials.Count; t++)
                {
                    int[] choice = trials[t];
                    if (Simulate(choice) is not PlanKey key)
                    {
                        stop = "budget";
                        break;
                    }

                    if (Accept(choice, key) && (winner is null || key.CompareTo(winnerKey) > 0))
                    {
                        winner = choice;
                        winnerKey = key;
                        rank = t;
                    }
                }

                if (winner is not null)
                {
                    current = winner;
                    best = winnerKey;
                    moved = true;
                    winnerRank = Math.Max(winnerRank, rank);
                }

                return stop;
            }
        }

        return Done("passes");
    }

    // Все сочетания осей пары; принимается лучший ключ, не хуже начального по U, C, X и с тем же H.
    internal static PlanResult Pair(PlanChain first, PlanChain second, int[] start, Func<int[], PlanKey> simulate, int budget)
    {
        int simulations = 0;
        PlanKey Simulate(int[] choice)
        {
            simulations++;
            return simulate(choice);
        }

        if (budget <= 0)
        {
            return new([.. start], default, default, "budget", 0, 0);
        }

        PlanKey baseline = Simulate(start);
        PlanKey best = baseline;
        int[] current = [.. start];
        string stop = "no-gain";
        for (int a = 0; a < first.AxesMm.Length; a++)
        {
            for (int b = 0; b < second.AxesMm.Length; b++)
            {
                if ((a == start[0] && b == start[1]) || baseline.IsClean)
                {
                    continue;
                }

                if (simulations >= budget)
                {
                    return new(current, best, baseline, "budget", simulations, 0);
                }

                PlanKey key = Simulate([a, b]);
                if (key.Keeps(baseline) && key.CompareTo(best) > 0)
                {
                    best = key;
                    current = [a, b];
                    stop = "pair-gain";
                }
            }
        }

        return new(current, best, baseline, stop, simulations, 0);
    }

    private static IEnumerable<int[]> PairMoves(IReadOnlyList<PlanChain> chains, int[] current, int a, int b)
    {
        int swapA = Find(chains[a], chains[b].AxesMm[current[b]]);
        int swapB = Find(chains[b], chains[a].AxesMm[current[a]]);
        if (swapA >= 0 && swapB >= 0)
        {
            yield return With(current, (a, swapA), (b, swapB));
        }

        foreach ((int stepA, int stepB) in new[] { (1, -1), (1, 1), (-1, -1) })
        {
            int axisA = Find(chains[a], chains[a].AxesMm[current[a]] + (stepA * chains[a].RowPitchMm));
            int axisB = Find(chains[b], chains[b].AxesMm[current[b]] + (stepB * chains[b].RowPitchMm));
            if (axisA >= 0 && axisB >= 0)
            {
                yield return With(current, (a, axisA), (b, axisB));
            }
        }
    }

    private static int Find(PlanChain chain, double axisMm) =>
        Array.FindIndex(chain.AxesMm, axis => Math.Abs(axis - axisMm) < SameAxisMm);

    private static int[] With(int[] current, params (int Chain, int Axis)[] moves)
    {
        int[] choice = [.. current];
        foreach ((int chain, int axis) in moves)
        {
            choice[chain] = axis;
        }

        return choice;
    }

    private static double Shift(IReadOnlyList<PlanChain> chains, int[] choice) =>
        chains.Select((chain, i) => Math.Abs(chain.AxesMm[choice[i]] - chain.AxesMm[0]) / chain.RowPitchMm).DefaultIfEmpty().Max();
}
