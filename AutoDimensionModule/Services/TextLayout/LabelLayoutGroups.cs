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
        TimeSpan timeLimit)
    {
        var budget = new Budget(preparation, checks, timeLimit);
        if (budget.Expired)
        {
            return null;
        }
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

    private static bool UnionByCandidateConflict(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelCandidate>[] candidates, LabelCandidate[] defaults, int[] parents, Budget budget)
    {
        var index = new LabelSpatialIndex(labels[0].Height * 8);
        var pools = new IReadOnlyList<LabelCandidate>[labels.Count];
        for (var i = 0; i < labels.Count; i++)
        {
            var pool = DependencyPool(candidates[i], defaults[i]);
            pools[i] = pool;
            var envelope = defaults[i].Envelope;
            for (var c = 0; c < pool.Count; c++)
            {
                if (budget.Expired)
                {
                    return false;
                }

                envelope = envelope.Union(pool[c].Envelope);
            }

            envelope = envelope.Expand(LabelLayoutConfig.GeometryToleranceFt);
            // В индексе только предыдущие тексты: каждая пара проверяется один раз.
            if (!index.Visit(envelope, neighbor => TryJoinPools(neighbor, i, pools, parents, budget)))
            {
                return false;
            }

            index.Add(i, envelope);
        }

        return true;
    }

    private static bool TryJoinPools(int firstId, int secondId, IReadOnlyList<LabelCandidate>[] pools, int[] parents, Budget budget)
    {
        if (budget.Expired)
        {
            return false;
        }

        int firstRoot = Root(parents, firstId);
        int secondRoot = Root(parents, secondId);
        if (firstRoot == secondRoot)
        {
            return true;
        }

        var first = pools[firstId];
        var second = pools[secondId];
        for (int i = 0; i < first.Count; i++)
        {
            var firstEnvelope = first[i].Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt);
            for (int j = 0; j < second.Count; j++)
            {
                if (budget.Expired)
                {
                    return false;
                }

                var secondEnvelope = second[j].Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt);
                if (!firstEnvelope.Intersects(secondEnvelope))
                {
                    continue;
                }

                if (!budget.TryCharge())
                {
                    return false;
                }

                if (LabelGeometry.Blocks(first[i], second[j]))
                {
                    parents[firstRoot] = secondRoot;
                    return true;
                }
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

            var ranges = new (LabelCandidate Min, LabelCandidate Max)[members.Count];
            var order = new int[members.Count];
            double gap = 0;
            for (var i = 0; i < members.Count; i++)
            {
                ranges[i] = AlongRange(candidates[members[i]], defaults[members[i]]);
                order[i] = i;
                gap = Math.Max(gap, labels[members[i]].OrderTolerance);
            }

            Array.Sort(order, (left, right) =>
            {
                var min = ranges[left].Min.AlongCoordinate.CompareTo(ranges[right].Min.AlongCoordinate);
                return min != 0 ? min : left.CompareTo(right);
            });

            var remainingSequence = new int[order.Length];
            int minimumSequence = int.MaxValue;
            for (int i = order.Length - 1; i >= 0; i--)
            {
                minimumSequence = Math.Min(minimumSequence, labels[members[order[i]]].Sequence);
                remainingSequence[i] = minimumSequence;
            }

            var active = new List<int>(members.Count);
            for (int i = 0; i < order.Length; i++)
            {
                if (budget.Expired)
                {
                    return false;
                }

                int current = order[i];
                for (var a = active.Count - 1; a >= 0; a--)
                {
                    // Раздельные диапазоны тоже зависимы при обратном Sequence.
                    if (ranges[active[a]].Max.AlongCoordinate + gap <= ranges[current].Min.AlongCoordinate + tol
                        && labels[members[active[a]]].Sequence < remainingSequence[i])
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
                    bool previousFirst = labels[members[previous]].Sequence < labels[members[current]].Sequence;
                    LabelCandidate earlier = previousFirst ? ranges[previous].Max : ranges[current].Max;
                    LabelCandidate later = previousFirst ? ranges[current].Min : ranges[previous].Min;
                    if (!LabelGeometry.ViolatesChainOrder(earlier, later))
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

    private static (LabelCandidate Min, LabelCandidate Max) AlongRange(IReadOnlyList<LabelCandidate> pool, LabelCandidate fallback)
    {
        var min = fallback;
        var max = min;
        foreach (var candidate in pool)
        {
            if (candidate.AlongCoordinate < min.AlongCoordinate)
            {
                min = candidate;
            }

            if (candidate.AlongCoordinate > max.AlongCoordinate)
            {
                max = candidate;
            }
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

    private sealed class Budget(Stopwatch clock, long checks, TimeSpan timeLimit)
    {
        private int _timeChecks;
        private bool _expired;
        internal long Checks = checks;

        internal bool Expired
        {
            get
            {
                // Частое чтение часов дороже пустых broad-phase проверок.
                if ((_timeChecks++ & 255) == 0)
                {
                    _expired |= clock.Elapsed >= timeLimit;
                }

                return _expired;
            }
        }

        internal bool TryCharge()
        {
            if (++Checks > LabelLayoutConfig.MaxPreparationChecks)
            {
                return false;
            }

            return !Expired;
        }
    }
}
