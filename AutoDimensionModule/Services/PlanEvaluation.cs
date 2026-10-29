using System.Globalization;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class PlanEvaluation(IReadOnlyList<PlanEvaluation.Chain> chains, Func<ChainFact, LabelMetrics, LabelPoint, List<LayoutLabel>> prepareLabels)
{
    internal sealed record Chain(ChainFact Fact, LabelMetrics Metrics, LabelPoint Normal, double RowPitchMm, double Sign, double[] AxesMm, LabelObstacles Obstacles, PlanXyIndex ObstacleIndex)
    {
        internal double CalculateShiftRows(int axis) => Math.Abs(AxesMm[axis] - AxesMm[0]) / RowPitchMm;

        internal double CalculateShiftMm(int axis) => Sign * (AxesMm[axis] - AxesMm[0]);

        internal ChainFact GetFactAtAxis(int axis) => Fact with
        {
            PerpMm = AxesMm[axis],
            FrontGapMm = Fact.FrontGapMm == int.MaxValue ? int.MaxValue : Fact.FrontGapMm - (int)Math.Round(CalculateShiftMm(axis)),
        };
    }

    private sealed record CachedView(PlanKey Key, int Labels, string[] Blocked, (int Chain, int Blocker)[] BlockedPairs, ConflictReport Conflicts,
        (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? Layout);
    private const int CachedViewCount = 2;

    private readonly Dictionary<(int Chain, int Axis, string Keep), List<LayoutLabel>> _labels = [];
    // Входы сессии неизменны; ключ включает оси всего вида, а не только текущего куска.
    private readonly Dictionary<string, CachedView> _views = [];
    private readonly Queue<string> _viewOrder = [];
    private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
    private readonly LabelBatchLayout.CandidateCache _candidateCache = new();
    // При фиксированных гранях X/D пары зависят только от двух выбранных осей.
    private readonly Dictionary<(int A, int AxisA, int B, int AxisB), (int X, int Segments)> _pairs = [];
    private readonly double[][] _positions = [.. chains.Select(static chain =>
        chain.Fact.Witnesses.Select(static witness => witness.AlongMm).OrderBy(static along => along).ToArray())];
    private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

    private readonly (ChainFact[] Chains, HashSet<PlanMeasure> Measures) _r0 = BuildBaseline(chains);

    internal string Times => $"faces {FormatNumber(_ledger.Elapsed.TotalMilliseconds)}, labels {FormatNumber(_build.Elapsed.TotalMilliseconds)}, " +
        $"crossings {FormatNumber(_crossings.Elapsed.TotalMilliseconds)}, layout {FormatNumber(_layout.Elapsed.TotalMilliseconds)}, conflicts {FormatNumber(_conflicts.Elapsed.TotalMilliseconds)}";

    internal int[] Current { get; } = new int[chains.Count];

    internal int LastLabels { get; private set; }

    internal int LayoutEvaluations { get; private set; }

    internal int LayoutCacheHits { get; private set; }

    internal int TruncatedLayouts { get; private set; }

    internal string[] LastBlocked { get; private set; } = [];

    internal (int Chain, int Blocker)[] LastBlockedPairs { get; private set; } = [];

    internal ConflictReport LastConflicts { get; private set; } = ConflictReport.Empty;

    internal bool CaptureLayout { get; init; }

    internal (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? LastLayout { get; private set; }

    internal ChainFact[] R0Chains => _r0.Chains;

    internal HashSet<PlanMeasure> R0 => _r0.Measures;

    internal PlanMeasure[] FindLostMeasures(int[] axes) => PlanCoverage.FindLostMeasures(R0, PlanCoverage.CollectMeasuredPairs(AssignReferences(chains, axes).Kept));

    internal double GetMaximumLabelWidthMm(int index)
    {
        ChainFact fact = chains[index].Fact;
        bool[] all = [.. fact.Witnesses.Select(static _ => true)];
        return GetLabelsAtAxis(index, 0, all).Select(static label => UnitManager.FootToMm(label.Width)).DefaultIfEmpty().Max();
    }

    internal PlanScreen ScreenPlan(int[] group, int[] choice)
    {
        int[] axes = ResolveAxes(group, choice);
        ChainFact[] facts = GetFacts(chains, axes);
        return new PlanScreen(EvaluateGeometry(axes, facts), true);
    }

    internal PlanKey EvaluatePlan(int[] group, int[] choice, bool layout, int abortUnresolved = int.MaxValue)
    {
        int[] axes = ResolveAxes(group, choice);
        string id = string.Join(",", axes);
        if (layout && TryReuseLayout(id) is PlanKey cached)
        {
            return cached;
        }

        if (layout)
        {
            LayoutEvaluations++;
        }

        _ledger.Start();
        (ChainFact[] kept, bool[][] keep, int[] rank) = AssignReferences(chains, axes);
        _ledger.Stop();
        PlanKey geometry = EvaluateGeometry(axes, kept);

        _build.Start();
        int[] members = [.. Enumerable.Range(0, chains.Count).OrderBy(m => rank[m])];
        var labels = new List<LayoutLabel>();
        var obstacles = new List<IReadOnlyList<LabelQuad>>();
        var owners = new List<Chain>();
        var ownerIndex = new List<int>();
        double shift = geometry.M;
        foreach (int m in members)
        {
            foreach (LayoutLabel label in GetLabelsAtAxis(m, axes[m], keep[m]))
            {
                labels.Add(label with { Id = labels.Count, ChainId = rank[m] });
                obstacles.Add(chains[m].Obstacles.Frames);
                owners.Add(chains[m]);
                ownerIndex.Add(m);
            }
        }

        _build.Stop();
        _layout.Start();
        LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.CreateDefaultCandidate)];
        LabelCandidate[] final = snapshots;
        LabelCandidate?[] placements = [];
        IReadOnlyList<LabelTrace>? traces = null;
        int unresolved = 0;
        if (layout && labels.Count > 0)
        {
            LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles, _indexes, abortUnresolved: abortUnresolved, cache: _candidateCache);
            if (result.Truncated)
            {
                TruncatedLayouts++;
                _layout.Stop();
                // U — первый критерий PlanKey, а отсечение сработало по доказанно неразмещаемым подписям:
                // настоящий U не меньше, план уже не обгонит лучший. Кешировать и считать конфликты не нужно.
                // Диагностика последнего полного расчёта остаётся: усечённый план отброшен и не должен её затирать.
                return geometry with { U = result.UnresolvedCount };
            }

            unresolved = result.UnresolvedCount;
            if (CaptureLayout)
            {
                LastLayout = ([.. labels], [.. obstacles], [.. owners.Select(static owner => owner.Fact.TraceId)], result);
            }
            final = LabelForecast.BuildCandidates(result.Plans, snapshots);
            placements = result.Placements;
            traces = result.Traces;
            LastBlocked = DescribeBlockedLabels(result, ownerIndex, axes);
            for (int i = 0; i < labels.Count && i < result.Placements.Length; i++)
            {
                if (result.Placements[i] is { } placed)
                {
                    shift += (placed.Position - snapshots[i].Position).Length / labels[i].RowPitch;
                }
            }
        }
        else
        {
            LastBlocked = [];
            LastBlockedPairs = [];
            if (layout)
            {
                LastLayout = null;
            }
        }

        _layout.Stop();
        LastLabels = labels.Count;
        _conflicts.Start();
        Func<int, LabelCandidate, int> hits = (i, candidate) => CountObstacleHits(owners[i], candidate.Frame);
        LastConflicts = LabelGeometry.BuildConflictReport(labels, snapshots, final, hits, i => owners[i].Fact.TraceId,
            i => i < placements.Length && placements[i] is not null, i => owners[i].Obstacles.Entries, traces);
        int conflicts = LastConflicts.Pairs.Length;

        _conflicts.Stop();
        PlanKey key = geometry with { U = unresolved, C = conflicts, M = shift };
        if (layout)
        {
            CacheLayout(id, key);
        }

        return key;
    }

    private PlanKey? TryReuseLayout(string id)
    {
        if (!_views.TryGetValue(id, out CachedView? cached))
        {
            return null;
        }

        LastLabels = cached.Labels;
        LastBlocked = cached.Blocked;
        LastBlockedPairs = cached.BlockedPairs;
        LastConflicts = cached.Conflicts;
        LastLayout = cached.Layout;
        LayoutCacheHits++;
        return cached.Key;
    }

    private void CacheLayout(string id, PlanKey key)
    {
        if (_views.Count == CachedViewCount)
        {
            _ = _views.Remove(_viewOrder.Dequeue());
        }

        _views.Add(id, new CachedView(key, LastLabels, LastBlocked, LastBlockedPairs, LastConflicts, LastLayout));
        _viewOrder.Enqueue(id);
    }

    private int[] ResolveAxes(int[] group, int[] choice)
    {
        int[] axes = [.. Current];
        for (int j = 0; j < group.Length; j++)
        {
            axes[group[j]] = choice[j];
        }

        return axes;
    }

    private PlanKey EvaluateGeometry(int[] axes, ChainFact[] facts)
    {
        _crossings.Start();
        int crossings = 0, segments = 0;
        for (int a = 0; a < chains.Count; a++)
        {
            for (int b = a + 1; b < chains.Count; b++)
            {
                var pair = GetGeometryPair(a, b, axes, facts);
                crossings += pair.X;
                segments += pair.Segments;
            }
        }

        _crossings.Stop();
        _ledger.Start();
        HashSet<PlanMeasure> measures = PlanCoverage.CollectMeasuredPairs(facts);
        int coverage = R0.Count(measures.Contains);
        _ledger.Stop();
        double shift = chains.Select((chain, i) => chain.CalculateShiftRows(axes[i])).Sum();
        return new PlanKey(0, 0, coverage, crossings, M: shift, D: segments == 0 ? 1 : -1);
    }

    private (int X, int Segments) GetGeometryPair(int a, int b, int[] axes, ChainFact[] facts)
    {
        var key = (a, axes[a], b, axes[b]);
        if (!_pairs.TryGetValue(key, out var pair))
        {
            bool parallel = DimensionAnalysis.IsParallel(facts[a], facts[b]);
            int x = DimensionAnalysis.CountWitnessCrossings(facts[a], facts[b], parallel)
                + DimensionAnalysis.CountWitnessCrossings(facts[b], facts[a], parallel);
            int duplicates = DimensionAnalysis.AreNeighboringChains(facts[a], facts[b])
                ? FaceDuplicates.Count(_positions[a], _positions[b]).Segments : 0;
            _pairs.Add(key, pair = (x, duplicates));
        }

        return pair;
    }

    private static ChainFact[] GetFacts(IReadOnlyList<Chain> chains, int[] axes) =>
        [.. chains.Select((chain, i) => chain.GetFactAtAxis(axes[i]))];

    private static (ChainFact[] Chains, HashSet<PlanMeasure> Measures) BuildBaseline(IReadOnlyList<Chain> chains)
    {
        ChainFact[] kept = AssignReferences(chains, new int[chains.Count]).Kept;
        return (kept, PlanCoverage.CollectMeasuredPairs(kept));
    }

    private static (ChainFact[] Kept, bool[][] Keep, int[] Rank) AssignReferences(IReadOnlyList<Chain> chains, int[] axes)
    {
        ChainFact[] facts = GetFacts(chains, axes);
        int[] rank = [.. Enumerable.Range(0, chains.Count)];
        bool[][] keep = [.. facts.Select(static fact => fact.Witnesses.Select(static _ => true).ToArray())];
        return (facts, keep, rank);
    }

    // Блокеры — по первым LabelTrace.MaxRejected отказам каждой подписи.
    private string[] DescribeBlockedLabels(LabelLayoutResult result, List<int> owner, int[] axes)
    {
        var byChain = new Dictionary<int, (int Count, SortedSet<int> Blockers)>();
        for (int i = 0; i < result.Placements.Length && result.Traces is { } traces; i++)
        {
            if (result.Placements[i] is not null)
            {
                continue;
            }

            int chain = owner[i];
            (int count, SortedSet<int> blockers) = byChain.TryGetValue(chain, out var entry) ? entry : (0, []);
            foreach ((_, int blocker) in traces[i].Rejected)
            {
                if (blocker >= 0 && owner[blocker] != chain)
                {
                    _ = blockers.Add(owner[blocker]);
                }
            }

            byChain[chain] = (count + 1, blockers);
        }

        LastBlockedPairs = [.. byChain.SelectMany(static item => item.Value.Blockers.Select(blocker => (Chain: item.Key, Blocker: blocker)))];

        return [.. byChain.OrderByDescending(static item => item.Value.Count).ThenBy(item => chains[item.Key].Fact.TraceId)
            .Select(item => $"{DescribeChainAxis(item.Key)} labels {item.Value.Count} <- {(item.Value.Blockers.Count == 0 ? "none" : string.Join(", ", item.Value.Blockers.Select(DescribeChainAxis)))}")];

        string DescribeChainAxis(int chain) => $"#{chains[chain].Fact.TraceId} (axis +{FormatNumber(chains[chain].CalculateShiftRows(axes[chain]))} of +{FormatNumber(chains[chain].CalculateShiftRows(chains[chain].AxesMm.Length - 1))})";
    }

    private static int CountObstacleHits(Chain owner, LabelQuad frame)
    {
        int hits = 0;
        owner.ObstacleIndex.Visit(frame.Bounds, k =>
        {
            if (frame.Intersects(owner.Obstacles.Frames[k]))
            {
                hits++;
            }
        });
        return hits;
    }

    private List<LayoutLabel> GetLabelsAtAxis(int chain, int axis, bool[] keep)
    {
        string mask = new([.. keep.Select(static kept => kept ? '1' : '0')]);
        if (!_labels.TryGetValue((chain, axis, mask), out List<LayoutLabel>? labels))
        {
            Chain item = chains[chain];
            ChainFact fact = item.GetFactAtAxis(axis) with { Witnesses = [.. item.Fact.Witnesses.Where((_, k) => keep[k])] };
            labels = fact.Witnesses.Count < 2 ? [] : prepareLabels(fact, item.Metrics, item.Normal);
            _labels.Add((chain, axis, mask), labels);
        }

        return labels;
    }

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
