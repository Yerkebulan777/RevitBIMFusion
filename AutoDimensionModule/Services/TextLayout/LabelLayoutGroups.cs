using System.Diagnostics;

namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelLayoutGroups
{
    internal static List<List<int>>? Build(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<LabelCandidate>[] candidates,
        LabelCandidate[] defaults,
        Stopwatch preparation,
        ref long checks,
        bool limitTime)
    {
        var budget = new Budget(preparation, checks, limitTime);
        var parents = new int[labels.Count];
        for (var i = 0; i < parents.Length; i++)
        {
            parents[i] = i;
        }

        bool ok = UnionByCandidateConflict(labels, candidates, defaults, parents, budget)
            && UnionByChainOrder(labels, candidates, defaults, parents, budget);
        checks = budget.Checks;
        if (!ok)
        {
            return null;
        }

        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < parents.Length; i++)
        {
            var root = Root(parents, i);
            if (!groups.TryGetValue(root, out var group))
            {
                groups.Add(root, group = []);
            }

            group.Add(i);
        }

        foreach (var group in groups.Values)
        {
            group.Sort((left, right) => Compare(labels[left], labels[right]));
        }

        var ordered = groups.Values.ToList();
        ordered.Sort((left, right) => Compare(labels[left[0]], labels[right[0]]));
        return ordered;
    }

    private static bool UnionByCandidateConflict(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<LabelCandidate>[] candidates,
        LabelCandidate[] defaults,
        int[] parents,
        Budget budget)
    {
        var index = new LabelSpatialIndex(labels[0].Height * 8);
        var owner = new List<int>();
        var items = new List<LabelCandidate>();
        for (var i = 0; i < labels.Count; i++)
        {
            IReadOnlyList<LabelCandidate> pool = DependencyPool(candidates[i], defaults[i]);
            for (var c = 0; c < pool.Count; c++)
            {
                int id = items.Count;
                index.Add(id, pool[c].Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt));
                owner.Add(i);
                items.Add(pool[c]);
            }
        }

        for (var c = 0; c < items.Count; c++)
        {
            int current = owner[c];
            bool complete = index.Visit(items[c].Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt), hit =>
            {
                int neighbor = owner[hit];
                if (neighbor <= current || Root(parents, current) == Root(parents, neighbor))
                {
                    return true;
                }

                if (!budget.TryCharge())
                {
                    return false;
                }

                if (LabelGeometry.Blocks(items[c], items[hit]))
                {
                    int left = Root(parents, current);
                    int right = Root(parents, neighbor);
                    parents[left] = right;
                }

                return true;
            });
            if (!complete)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<LabelCandidate> DependencyPool(IReadOnlyList<LabelCandidate> valid, LabelCandidate fallback)
    {
        if (valid.Count == 0)
        {
            return [fallback];
        }

        for (int i = 0; i < valid.Count; i++)
        {
            if (valid[i].CandidateKey == fallback.CandidateKey)
            {
                return valid;
            }
        }

        var pool = new List<LabelCandidate>(valid.Count + 1) { fallback };
        pool.AddRange(valid);
        return pool;
    }

    private static bool UnionByChainOrder(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<LabelCandidate>[] candidates,
        LabelCandidate[] defaults,
        int[] parents,
        Budget budget)
    {
        var chains = new Dictionary<int, List<int>>();
        for (var i = 0; i < labels.Count; i++)
        {
            var chainId = labels[i].ChainId;
            if (!chains.TryGetValue(chainId, out var members))
            {
                chains.Add(chainId, members = []);
            }

            members.Add(i);
        }

        var tol = LabelLayoutConfig.GeometryToleranceFt;
        foreach (var members in chains.Values)
        {
            if (members.Count < 2)
            {
                continue;
            }

            var ranges = new (double Min, double Max)[members.Count];
            var order = new int[members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                ranges[i] = AlongRange(candidates[members[i]], defaults[members[i]]);
                order[i] = i;
            }

            Array.Sort(order, (left, right) =>
            {
                var min = ranges[left].Min.CompareTo(ranges[right].Min);
                return min != 0 ? min : left.CompareTo(right);
            });

            var active = new List<int>(members.Count);
            foreach (var current in order)
            {
                for (var a = active.Count - 1; a >= 0; a--)
                {
                    if (ranges[active[a]].Max <= ranges[current].Min + tol)
                    {
                        active.RemoveAt(a);
                    }
                }

                for (var a = 0; a < active.Count; a++)
                {
                    if (!budget.TryCharge())
                    {
                        return false;
                    }

                    var previous = active[a];
                    if (labels[members[previous]].Sequence == labels[members[current]].Sequence)
                    {
                        continue;
                    }

                    var left = Root(parents, members[previous]);
                    var right = Root(parents, members[current]);
                    parents[left] = right;
                }

                active.Add(current);
            }
        }

        return true;
    }

    private static (double Min, double Max) AlongRange(IReadOnlyList<LabelCandidate> pool, LabelCandidate fallback)
    {
        var min = fallback.AlongCoordinate;
        var max = min;
        foreach (var candidate in pool)
        {
            min = Math.Min(min, candidate.AlongCoordinate);
            max = Math.Max(max, candidate.AlongCoordinate);
        }

        return (min, max);
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }

        return index;
    }

    private static int Compare(LayoutLabel left, LayoutLabel right)
    {
        var x = left.Origin.X.CompareTo(right.Origin.X);
        if (x != 0)
        {
            return x;
        }

        var y = left.Origin.Y.CompareTo(right.Origin.Y);
        if (y != 0)
        {
            return y;
        }

        var chain = string.CompareOrdinal(left.ChainKey, right.ChainKey);
        if (chain != 0)
        {
            return chain;
        }

        var sequence = left.Sequence.CompareTo(right.Sequence);
        return sequence != 0 ? sequence : string.CompareOrdinal(LabelCandidates.TextKey(left), LabelCandidates.TextKey(right));
    }

    private sealed class Budget(Stopwatch clock, long checks, bool limitTime)
    {
        internal long Checks = checks;

        internal bool TryCharge()
        {
            if (++Checks > LabelLayoutConfig.MaxPreparationChecks)
            {
                return false;
            }

            return !limitTime || (Checks & 255) != 0 || clock.ElapsedMilliseconds <= LabelLayoutConfig.ViewBudgetMs;
        }
    }
}
