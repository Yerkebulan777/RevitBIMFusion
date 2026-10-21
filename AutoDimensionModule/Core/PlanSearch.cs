using AutoDimensionModule.Services;

namespace AutoDimensionModule.Core;

// Счёт варианта плана: больше — лучше. Порядок: −U, −C, H, −X, S, Q, −M (раздел 5 Planning).
internal readonly record struct PlanKey(int U, int C, int H, int X, double S = 1, double Q = 0, double M = 0) : IComparable<PlanKey>
{
    internal bool IsClean => U == 0 && C == 0 && X == 0 && S >= 1;

    // Кортеж сравнивается лексикографически; «меньше — лучше» — поменяны местами стороны.
    public int CompareTo(PlanKey other) =>
        (other.U, other.C, H, other.X, S, Q, other.M).CompareTo((U, C, other.H, X, other.S, other.Q, M));

    // Ограничения baseline: ни U, ни C, ни X не хуже, охват тот же.
    internal bool Keeps(PlanKey baseline) => U <= baseline.U && C <= baseline.C && X <= baseline.X && H == baseline.H;
}

// Цепочка для поиска: оси-кандидаты в мм (индекс 0 — baseline) и шаг ряда. Отсев осей — до поиска.
internal sealed record PlanChain(int TraceId, double[] AxesMm, double RowPitchMm);

// Pruned — ходы, отсеянные без раскладки по X/H; WinnerRank — худшее место принятого хода в порядке отсева (−1 — ходов не было).
internal sealed record PlanResult(int[] Choice, PlanKey Key, PlanKey Baseline, string Stop, int Simulations, int Screens, int Pruned = 0, int WinnerRank = -1);

// Зоны влияния цепочек → группы. Группа — индексы цепочек по возрастанию; группы — по первому индексу.
internal static class PlanGroups
{
    // Прямоугольник в базисе цепочки (d = (dx, dy), n = (−dy, dx)) → AABB в плане, мм.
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

    // Группа крупнее max — куски обходом в ширину от меньшего индекса: соседи по зонам попадают в один кусок.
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

            // Не вошедшие в кусок возвращаются в обход.
            left.UnionWith(queue);
            piece.Sort();
            pieces.Add([.. piece]);
        }

        return [.. pieces];
    }

    // Цепочки вне куска, чьи зоны задевают кусок: их подписи участвуют в раскладке на текущих осях.
    internal static int[] Context(int[] piece, IReadOnlyList<XyBox> zones, int[] group)
    {
        var inside = new HashSet<int>(piece);
        return [.. group.Where(other => !inside.Contains(other) && piece.Any(i => zones[i].Overlaps(zones[other])))];
    }
}

// Поиск осей одной группы (раздел 7 Planning). Чистый: simulate — раскладка варианта, screen — ключ без раскладки.
// X и H у screen те же, что у simulate (от раскладки не зависят): ход с X хуже baseline или другим H не раскладывается.
// Выбор — индекс оси в AxesMm для каждой цепочки группы.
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
            return Done("budget");
        }

        if (baseline.IsClean)
        {
            return Done("clean");
        }

        // Строго лучше и в ограничениях; ничья ключа → меньший макс. сдвиг в рядах.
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

            // Отсев → симуляция лучших trialMoves; принимается лучший из них. null — бюджет не кончился.
            string? Try(IEnumerable<int[]> candidates)
            {
                var screened = candidates.Select(choice => (Choice: choice, Key: screen(choice))).ToList();
                screens += screened.Count;
                // Точно: Keeps требует X ≤ baseline и тот же H, а их раскладка не меняет.
                var allowed = screened.Where(move => move.Key.X <= baseline.X && move.Key.H == baseline.H).ToList();
                pruned += screened.Count - allowed.Count;
                List<int[]> trials = [.. allowed
                    .OrderByDescending(static move => move.Key)
                    .Take(trialMoves)
                    .Select(static move => move.Choice)];
                int[]? winner = null;
                int rank = -1;
                PlanKey winnerKey = best;
                for (int t = 0; t < trials.Count; t++)
                {
                    int[] choice = trials[t];
                    if (Simulate(choice) is not PlanKey key)
                    {
                        return "budget";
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

                return null;
            }
        }

        return Done("passes");
    }

    // Обмен осями (ось соседа есть в своём наборе) и совместный сдвиг на шаг ряда: (+1, −1), (+1, +1), (−1, −1).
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
