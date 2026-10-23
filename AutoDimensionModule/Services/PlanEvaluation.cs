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

    private readonly Dictionary<(int Chain, int Axis, string Keep), List<LayoutLabel>> _labels = [];
    private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
    private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

    private readonly (ChainFact[] Chains, HashSet<PlanMeasure> Measures) _r0 = BuildBaseline(chains);

    internal string Times => $"faces {FormatNumber(_ledger.Elapsed.TotalMilliseconds)}, labels {FormatNumber(_build.Elapsed.TotalMilliseconds)}, " +
        $"crossings {FormatNumber(_crossings.Elapsed.TotalMilliseconds)}, layout {FormatNumber(_layout.Elapsed.TotalMilliseconds)}, conflicts {FormatNumber(_conflicts.Elapsed.TotalMilliseconds)}";

    internal int[] Current { get; } = new int[chains.Count];

    internal int LastLabels { get; private set; }

    internal string[] LastBlocked { get; private set; } = [];

    internal (int Chain, int Blocker)[] LastBlockedPairs { get; private set; } = [];

    internal ConflictReport LastConflicts { get; private set; } = ConflictReport.Empty;

    internal ChainFact[] R0Chains => _r0.Chains;

    internal HashSet<PlanMeasure> R0 => _r0.Measures;

    internal PlanMeasure[] FindLostMeasures(int[] axes) => PlanCoverage.FindLostMeasures(R0, PlanCoverage.CollectMeasuredPairs(AssignReferences(chains, axes).Kept));

    internal double GetMaximumLabelWidthMm(int index)
    {
        ChainFact fact = chains[index].Fact;
        bool[] all = [.. fact.Witnesses.Select(static _ => true)];
        return GetLabelsAtAxis(index, 0, all).Select(static label => UnitManager.FootToMm(label.Width)).DefaultIfEmpty().Max();
    }

    internal PlanKey EvaluatePlan(int[] group, int[] choice, int[] context, bool layout)
    {
        int[] axes = [.. Current];
        for (int j = 0; j < group.Length; j++)
        {
            axes[group[j]] = choice[j];
        }

        _ledger.Start();
        (ChainFact[] kept, bool[][] keep, int[] rank) = AssignReferences(chains, axes);
        HashSet<PlanMeasure> measures = PlanCoverage.CollectMeasuredPairs(kept);
        int coverage = R0.Count(measures.Contains);
        _ledger.Stop();

        _build.Start();
        var inGroup = new HashSet<int>(group);
        int[] members = [.. group.Concat(context).OrderBy(m => rank[m])];
        var labels = new List<LayoutLabel>();
        var obstacles = new List<IReadOnlyList<LabelQuad>>();
        var owners = new List<Chain>();
        var ownerIndex = new List<int>();
        double shift = group.Sum(g => chains[g].CalculateShiftRows(axes[g]));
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
        _crossings.Start();
        int crossings = 0;
        foreach (int a in members)
        {
            foreach (int b in members)
            {
                crossings += a == b || (!inGroup.Contains(a) && !inGroup.Contains(b)) ? 0 : DimensionAnalysis.CountWitnessCrossings(kept[a], kept[b], DimensionAnalysis.IsParallel(kept[a], kept[b]));
            }
        }

        _crossings.Stop();
        _layout.Start();
        LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.CreateDefaultCandidate)];
        LabelCandidate[] final = snapshots;
        LabelCandidate?[] placements = [];
        IReadOnlyList<LabelTrace>? traces = null;
        int unresolved = 0;
        if (layout && labels.Count > 0)
        {
            LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles, _indexes);
            unresolved = result.UnresolvedCount;
            final = LabelForecast.BuildCandidates(result.Plans, snapshots);
            placements = result.Placements;
            traces = result.Traces;
            if (group.Length == chains.Count)
            {
                LastBlocked = DescribeBlockedLabels(result, ownerIndex, axes);
            }
            for (int i = 0; i < labels.Count && i < result.Placements.Length; i++)
            {
                if (result.Placements[i] is { } placed)
                {
                    shift += (placed.Position - snapshots[i].Position).Length / labels[i].RowPitch;
                }
            }
        }

        _layout.Stop();
        LastLabels = labels.Count;
        _conflicts.Start();
        Func<int, LabelCandidate, int> hits = (i, candidate) => CountObstacleHits(owners[i], candidate.Frame);
        int conflicts;
        if (group.Length == chains.Count)
        {
            LastConflicts = LabelGeometry.BuildConflictReport(labels, snapshots, final, hits, i => owners[i].Fact.TraceId, i => i < placements.Length && placements[i] is not null, i => owners[i].Obstacles.Entries, traces);
            conflicts = LastConflicts.Pairs.Length;
        }
        else
        {
            conflicts = LabelGeometry.CountConflicts(final, hits);
        }

        _conflicts.Stop();
        return new PlanKey(unresolved, conflicts, coverage, crossings, M: shift);
    }

    private static (ChainFact[] Chains, HashSet<PlanMeasure> Measures) BuildBaseline(IReadOnlyList<Chain> chains)
    {
        ChainFact[] kept = AssignReferences(chains, new int[chains.Count]).Kept;
        return (kept, PlanCoverage.CollectMeasuredPairs(kept));
    }

    private static (ChainFact[] Kept, bool[][] Keep, int[] Rank) AssignReferences(IReadOnlyList<Chain> chains, int[] axes)
    {
        ChainFact[] facts = [.. chains.Select((chain, i) => chain.GetFactAtAxis(axes[i]))];
        var ledger = new ReferenceLedger.Placement(facts);
        int[] rank = new int[chains.Count];
        for (int r = 0; r < ledger.Order.Length; r++)
        {
            rank[ledger.Order[r]] = r;
        }

        bool[][] keep = [.. Enumerable.Range(0, chains.Count).Select(ledger.GetExpectedReferences)];
        ChainFact[] kept = [.. facts.Select((fact, i) => fact with { Witnesses = [.. fact.Witnesses.Where((_, k) => keep[i][k])] })];
        return (kept, keep, rank);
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
