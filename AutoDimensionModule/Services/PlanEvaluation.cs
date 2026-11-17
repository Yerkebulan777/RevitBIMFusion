using System.Globalization;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed class PlanEvaluation(IReadOnlyList<PlanEvaluation.Chain> chains, Func<ChainFact, LabelMetrics, LabelPoint, List<LayoutLabel>> prepareLabels, IReadOnlyList<PlanEvaluation.Chain>? depthBaseline = null, TraceIds? traceIds = null)
{
    private const double OutlineEndTrimMm = 1;

    internal sealed record Chain(ChainFact Fact, LabelMetrics Metrics, LabelPoint Normal, double RowPitchMm, double Sign, double[] AxesMm, LabelObstacles Obstacles, PlanXyIndex ObstacleIndex)
    {
        internal DimLine? Source { get; init; }
        internal Func<DimLine, DimLine>? Rescore { get; init; }
        internal IReadOnlyList<PlanWallAxes.Axis> ShiftObstacles { get; init; } = [];
        internal IReadOnlyList<PlanWallAxes.Axis> ScoreObstacles { get; init; } = [];

        internal double CalculateShiftRows(int axis) => Math.Abs(AxesMm[axis] - AxesMm[0]) / RowPitchMm;

        internal double CalculateShiftMm(int axis) => Sign * (AxesMm[axis] - AxesMm[0]);

        internal ChainFact GetFactAtAxis(int axis) => Fact with
        {
            PerpMm = AxesMm[axis],
            FrontGapMm = Fact.FrontGapMm == int.MaxValue ? int.MaxValue : Fact.FrontGapMm - (int)Math.Round(CalculateShiftMm(axis)),
        };
    }

    private sealed record CachedView(PlanKey Key, int Labels, string[] Blocked, (int Chain, int Blocker)[] BlockedPairs, PlanFocus Focus, ConflictReport Conflicts,
        (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? Layout, int[] ChainRanks);
    private sealed record ChainDepthState(
        int ChainIndex,
        DimLine Source,
        DimLine Before,
        bool HadSource,
        int BeforeDepthMm,
        PlanWallAxes.Axis[] FilteredWalls,
        int[] ParallelSelectedIndices,
        int[] ParallelChainIndices);
    private const int CachedViewCount = 2;

    internal static readonly (double ShiftMm, double MinSpaceMm)[] FineNeighborShifts =
    [
        (25, 250),
        (50, 500),
        (100, 1000),
        (150, 1500),
        (200, 2000),
        (250, 2500),
        (300, 3000),
    ];

    internal static (int BlockedFits, List<int> BlockingChainIndexes) FindBlockedFitBlockers((LayoutLabel[] Labels, LabelLayoutResult Result)? layout, int[] chainRanks)
    {
        if (layout is not { } data || data.Result.Traces is not { } traces)
        {
            return (0, []);
        }

        var rankToChain = new Dictionary<int, int>(chainRanks.Length);
        for (int m = 0; m < chainRanks.Length; m++)
        {
            rankToChain[chainRanks[m]] = m;
        }

        int blocked = 0;
        var blockerChains = new HashSet<int>();
        for (int i = 0; i < data.Labels.Length && i < traces.Count; i++)
        {
            LabelTrace trace = traces[i];
            LabelCandidate? placement = i < data.Result.Placements.Length ? data.Result.Placements[i] : null;
            if (!trace.Role.IsFit || (placement is { Row: 0, IsNeighborLine: false } && !trace.FitFallback))
            {
                continue;
            }

            blocked++;
            if (trace.BlockingLineChains is null)
            {
                continue;
            }

            foreach (int rank in trace.BlockingLineChains)
            {
                if (rankToChain.TryGetValue(rank, out int chainIndex))
                {
                    blockerChains.Add(chainIndex);
                }
            }
        }

        return (blocked, [.. blockerChains]);
    }

    private readonly Dictionary<(int Chain, int Axis), List<LayoutLabel>> _labels = [];
    private readonly Dictionary<(int Chain, int Axis), DimLineCrowding.PreparedLine> _scoredLines = [];
    // Входы сессии неизменны; ключ включает оси всего вида, а не только текущего куска.
    private readonly Dictionary<string, CachedView> _views = [];
    private readonly Dictionary<string, PlanKey> _geometry = [];
    private readonly Queue<string> _viewOrder = [];
    private readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> _indexes = [];
    private readonly LabelBatchLayout.CandidateCache _candidateCache = new();
    // При фиксированных гранях X/D пары зависят только от двух выбранных осей.
    private readonly Dictionary<(int A, int AxisA, int B, int AxisB), (int X, int Faces, FaceDuplicates.Duplicate[] Segments)> _pairs = [];
    private readonly System.Diagnostics.Stopwatch _ledger = new(), _build = new(), _crossings = new(), _layout = new(), _conflicts = new();

    private readonly (ChainFact[] Chains, HashSet<PlanMeasure> Measures) _r0 = BuildBaseline(chains);
    private readonly List<FaceDuplicates.Duplicate> _duplicateBaseline = FaceDuplicates.Collect([.. (depthBaseline ?? chains).Select(static chain => chain.Fact)]);
    private readonly DimLine[] _depthSources = [.. (depthBaseline ?? chains).Select(static chain => chain.Source).OfType<DimLine>()];
    private readonly Dictionary<int, Chain> _depthByTrace = (depthBaseline ?? chains).Where(static chain => chain.Source is not null).ToDictionary(static chain => chain.Source!.TraceId);
    private ChainDepthState[]? _depthStates;
    private int[]? _clearanceChoice;
    private DimLine?[] _clearancePositions = [];
    private DimLine[]?[] _clearanceNeighbours = [];

    internal string Times => $"faces {FormatNumber(_ledger.Elapsed.TotalMilliseconds)}, labels {FormatNumber(_build.Elapsed.TotalMilliseconds)}, " +
        $"crossings {FormatNumber(_crossings.Elapsed.TotalMilliseconds)}, layout {FormatNumber(_layout.Elapsed.TotalMilliseconds)}, conflicts {FormatNumber(_conflicts.Elapsed.TotalMilliseconds)}";

    internal int[] Current { get; } = new int[chains.Count];

    internal int LastLabels { get; private set; }

    internal int LayoutEvaluations { get; private set; }

    internal int LayoutCacheHits { get; private set; }

    internal int TruncatedLayouts { get; private set; }

    internal int CandidateCacheMisses => _candidateCache.Misses;

    internal string[] LastBlocked { get; private set; } = [];

    internal (int Chain, int Blocker)[] LastBlockedPairs { get; private set; } = [];

    internal PlanFocus LastFocus { get; private set; } = PlanFocus.Empty;

    internal ConflictReport LastConflicts { get; private set; } = ConflictReport.Empty;

    internal bool CaptureLayout { get; init; }

    internal (LayoutLabel[] Labels, IReadOnlyList<LabelQuad>[] Obstacles, int[] TraceIds, LabelLayoutResult Result)? LastLayout { get; private set; }

    internal int[] LastChainRanks { get; private set; } = [];

    internal ChainFact[] R0Chains => _r0.Chains;

    internal bool HasMoveClearance(int[] current, int[] next, IReadOnlyList<PlanWallAxes.Axis> obstacles)
    {
        if (_clearanceChoice is null || !_clearanceChoice.SequenceEqual(current))
        {
            _clearanceChoice = [.. current];
            _clearancePositions = [.. chains.Select((chain, i) => chain.Source is DimLine line
                ? line with { PerpOffset = line.PerpOffset + UnitManager.MmToFoot(chain.CalculateShiftMm(current[i])) }
                : null)];
            _clearanceNeighbours = new DimLine[chains.Count][];
        }
        for (int i = 0; i < chains.Count; i++)
        {
            if (current[i] == next[i] || chains[i].Source is not DimLine source)
            {
                continue;
            }

            DimLine line = _clearancePositions[i]!;
            double targetShift = chains[i].CalculateShiftMm(next[i]);
            DimLine target = source with { PerpOffset = source.PerpOffset + UnitManager.MmToFoot(targetShift) };
            DimLine[] neighbours = _clearanceNeighbours[i] ??= [.. _clearancePositions.Where((_, index) => index != i).OfType<DimLine>()];
            if (!PlanWallAxes.HasMovementClearance(line, target, obstacles, neighbours))
            {
                return false;
            }
        }
        return true;
    }

    internal HashSet<PlanMeasure> R0 => _r0.Measures;

    internal PlanMeasure[] FindLostMeasures(int[] axes) => PlanCoverage.FindLostMeasures(R0, PlanCoverage.CollectMeasuredPairs(GetFacts(chains, axes)));

    internal PlanFocus FindFocus(int[] group, int[] choice)
    {
        _ = EvaluatePlan(group, choice, layout: true);
        return LastFocus;
    }

    internal PlanScreen ScreenPlan(int[] group, int[] choice)
    {
        int[] axes = ResolveAxes(group, choice);
        string id = string.Join(",", axes);
        return new PlanScreen(EvaluateGeometry(id, axes), true);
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

        PlanKey geometry = EvaluateGeometry(id, axes);

        _build.Start();
        var labels = new List<LayoutLabel>();
        var obstacles = new List<IReadOnlyList<LabelQuad>>();
        var owners = new List<Chain>();
        var ownerIndex = new List<int>();
        double shift = geometry.M;
        int[] order = layout ? DimensionAnalysis.PlacementOrder(GetPlacementFacts(axes)) : [.. Enumerable.Range(0, chains.Count)];
        var chainRanks = new int[chains.Count];
        for (int rank = 0; rank < order.Length; rank++)
        {
            int m = order[rank];
            chainRanks[m] = rank;
            foreach (LayoutLabel label in GetLabelsAtAxis(m, axes[m]))
            {
                labels.Add(label with { Id = labels.Count, ChainId = rank });
                obstacles.Add(chains[m].Obstacles.Frames);
                owners.Add(chains[m]);
                ownerIndex.Add(m);
            }
        }

        _build.Stop();
        _layout.Start();
        var chainLines = new ChainDimensionLine[chains.Count];
        for (int m = 0; m < chains.Count; m++)
        {
            ChainFact fact = chains[m].Fact;
            double perpMm = chains[m].AxesMm[axes[m]];
            double overhangMm = DimensionThresholds.DimensionLineOverhangMm;
            LabelQuad lineQuad = LabelGeometry.CreateDimensionLineQuad(fact.AlongMinMm, fact.AlongMaxMm, perpMm, fact.Dx, fact.Dy, overhangMm);
            chainLines[m] = new ChainDimensionLine(chainRanks[m], lineQuad);
        }

        LabelCandidate[] snapshots = [.. labels.Select(LabelCandidates.CreateDefaultCandidate)];
        LabelCandidate[] final = snapshots;
        LabelCandidate?[] placements = [];
        IReadOnlyList<LabelTrace>? traces = null;
        int unresolved = 0;
        if (layout && labels.Count > 0)
        {
            LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(labels, obstacles, _indexes, abortUnresolved: abortUnresolved, cache: _candidateCache, chainLines: chainLines);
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
                LastChainRanks = chainRanks;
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
                LastChainRanks = [];
            }
        }

        _layout.Stop();
        LastLabels = labels.Count;
        _conflicts.Start();
        Func<int, LabelCandidate, int> hits = (i, candidate) =>
            CountObstacleHits(owners[i], candidate.Frame) + LabelGeometry.CountDimensionLineHits(labels[i].ChainId, candidate, chainLines);
        LastConflicts = LabelGeometry.BuildConflictReport(labels, snapshots, final, hits, i => owners[i].Fact.TraceId,
            i => i < placements.Length && placements[i] is not null, i => owners[i].Obstacles.Entries, traces);
        int conflicts = LastConflicts.Pairs.Length;

        _conflicts.Stop();
        PlanKey key = geometry with { U = unresolved, C = conflicts, M = shift, R = traces?.Count(static trace => trace.LineFirst) ?? 0 };
        if (layout)
        {
            LastFocus = BuildFocus(placements, traces, ownerIndex, LastConflicts.IndexedPairs);
            CacheLayout(id, key);
        }

        return key;
    }

    private ChainFact[] GetPlacementFacts(int[] axes)
    {
        ChainFact[] facts = [.. chains.Select(static chain => chain.Fact)];
        if (!chains.Any(static chain => chain.Rescore is not null))
        {
            return facts;
        }

        var positioned = new DimLine?[chains.Count];
        for (int i = 0; i < chains.Count; i++)
        {
            Chain chain = chains[i];
            if (chain.Source is not DimLine source)
            {
                continue;
            }

            var key = (i, axes[i]);
            if (chain.Rescore is null)
            {
                positioned[i] = source with { PerpOffset = source.PerpOffset + UnitManager.MmToFoot(chain.CalculateShiftMm(axes[i])) };
                continue;
            }
            if (!_scoredLines.TryGetValue(key, out DimLineCrowding.PreparedLine scored))
            {
                DimLine line = source with { PerpOffset = source.PerpOffset + UnitManager.MmToFoot(chain.CalculateShiftMm(axes[i])) };
                DimLine rescored = chain.Rescore(line);
                scored = DimLineCrowding.Prepare(rescored, chain.ScoreObstacles);
                _scoredLines.Add(key, scored);
            }
            positioned[i] = scored.Line;
        }

        DimLine[] neighbours = [.. positioned.OfType<DimLine>()];
        for (int i = 0; i < chains.Count; i++)
        {
            if (chains[i].Rescore is not null && positioned[i] is not null)
            {
                DimLine updated = DimLineCrowding.RecalculateCrowdingAndCrossings(_scoredLines[(i, axes[i])], neighbours);
                facts[i] = facts[i] with { Score = updated.Score };
            }
        }
        return facts;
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
        LastFocus = cached.Focus;
        LastConflicts = cached.Conflicts;
        LastLayout = cached.Layout;
        LastChainRanks = cached.ChainRanks;
        LayoutCacheHits++;
        return cached.Key;
    }

    private void CacheLayout(string id, PlanKey key)
    {
        if (_views.Count == CachedViewCount)
        {
            _ = _views.Remove(_viewOrder.Dequeue());
        }

        _views.Add(id, new CachedView(key, LastLabels, LastBlocked, LastBlockedPairs, LastFocus, LastConflicts, LastLayout, LastChainRanks));
        _viewOrder.Enqueue(id);
    }

    private PlanFocus BuildFocus(LabelCandidate?[] placements, IReadOnlyList<LabelTrace>? traces, List<int> owner, List<(int A, int B)> conflicts)
    {
        var problems = new SortedSet<int>();
        for (int i = 0; i < placements.Length; i++)
        {
            if (placements[i] is null || traces is not null && traces[i].LineFirst)
            {
                _ = problems.Add(owner[i]);
            }
        }

        var collisions = new SortedSet<(int A, int B)>(LastBlockedPairs.Select(static pair => (Math.Min(pair.Chain, pair.Blocker), Math.Max(pair.Chain, pair.Blocker))));
        foreach ((int a, int b) in conflicts)
        {
            _ = problems.Add(owner[a]);
            if (b >= 0 && owner[a] != owner[b])
            {
                _ = problems.Add(owner[b]);
                _ = collisions.Add((Math.Min(owner[a], owner[b]), Math.Max(owner[a], owner[b])));
            }
        }

        return new PlanFocus([.. problems], [.. collisions]);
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

    private PlanKey EvaluateGeometry(string id, int[] axes)
    {
        if (_geometry.TryGetValue(id, out PlanKey cached))
        {
            return cached;
        }

        _ledger.Start();
        ChainFact[] facts = GetFacts(chains, axes);
        _ledger.Stop();

        _crossings.Start();
        int crossings = 0;
        int duplicateFaces = 0;
        var segments = new List<FaceDuplicates.Duplicate>();
        for (int a = 0; a < chains.Count; a++)
        {
            for (int b = a + 1; b < chains.Count; b++)
            {
                var pair = GetGeometryPair(a, b, axes, facts);
                crossings += pair.X;
                duplicateFaces += pair.Faces;
                segments.AddRange(pair.Segments);
            }
        }

        _crossings.Stop();
        _ledger.Start();
        HashSet<PlanMeasure> measures = PlanCoverage.CollectMeasuredPairs(facts);
        int coverage = R0.Count(measures.Contains);
        _ledger.Stop();
        double shift = chains.Select((chain, i) => chain.CalculateShiftRows(axes[i])).Sum();
        var key = new PlanKey(0, 0, coverage, crossings, M: shift, D: PlanKey.DuplicateRank(duplicateFaces))
        {
            HasDepthViolation = HasInsufficientDepth(axes),
            HasNewDuplicates = segments.Count > 0 && FaceDuplicates.HasNewSegments(_duplicateBaseline, segments, traceIds),
        };
        _geometry.Add(id, key);
        return key;
    }

    private bool HasInsufficientDepth(int[] axes)
    {
        ChainDepthState[] states = _depthStates ??= BuildDepthStates();
        if (states.Length == 0 || depthBaseline is null && axes.All(static axis => axis == 0))
        {
            return false;
        }

        var selected = new DimLine[states.Length];
        for (int s = 0; s < states.Length; s++)
        {
            ChainDepthState state = states[s];
            double shiftMm = chains[state.ChainIndex].CalculateShiftMm(axes[state.ChainIndex]);
            selected[s] = state.Source with { PerpOffset = state.Source.PerpOffset + UnitManager.MmToFoot(shiftMm) };
        }

        for (int s = 0; s < states.Length; s++)
        {
            ChainDepthState state = states[s];
            Chain chain = chains[state.ChainIndex];
            DimLine positioned = selected[s];
            DimLine before = state.Before;
            double shiftMm = UnitManager.FootToMm(positioned.ProjectInto(before).PerpOffset - before.PerpOffset);
            if (Math.Abs(shiftMm) < 1e-6)
            {
                shiftMm = 0;
            }

            if (depthBaseline is null && shiftMm == 0 && !HasMovedParallelNeighbour(state, axes))
            {
                continue;
            }

            DimLine[] relevantSelected = BuildRelevantSelected(state, selected);
            double side = shiftMm < 0 ? -1 : 1;
            double minDepthMm = DimensionThresholds.ResolveRoomOffsetMm(side * before.ShiftNormal.X, side * before.ShiftNormal.Y) + chain.RowPitchMm / 2;
            if (state.HadSource && shiftMm == 0)
            {
                minDepthMm = Math.Min(minDepthMm, state.BeforeDepthMm);
            }
            else if (shiftMm != 0)
            {
                DimLine toward = shiftMm < 0 ? before with { ShiftNormal = before.ShiftNormal.Negate(), PerpOffset = -before.PerpOffset } : before;
                int initialDepthMm = PlanWallAxes.MeasureShiftDepthMm(toward, state.FilteredWalls, relevantSelected);
                if (Math.Abs(shiftMm) >= initialDepthMm)
                {
                    return true;
                }
            }

            int depthMm = PlanWallAxes.MeasureShiftDepthMm(before, state.FilteredWalls, relevantSelected, shiftMm);
            if (depthMm < minDepthMm)
            {
                return true;
            }
        }

        return false;
    }

    private ChainDepthState[] BuildDepthStates()
    {
        var items = new List<(int ChainIndex, DimLine Source)>(chains.Count);
        for (int i = 0; i < chains.Count; i++)
        {
            if (chains[i].Source is DimLine source)
            {
                items.Add((i, source));
            }
        }

        if (items.Count == 0)
        {
            return [];
        }

        var states = new ChainDepthState[items.Count];
        for (int s = 0; s < items.Count; s++)
        {
            (int chainIndex, DimLine source) = items[s];
            Chain chain = chains[chainIndex];
            bool hadSource = _depthByTrace.TryGetValue(source.TraceId, out Chain? original);
            DimLine before = original?.Source ?? source;
            PlanWallAxes.Axis[] filteredWalls = [.. chain.ShiftObstacles.Where(wall => IsRelevantObstacle(before, wall))];
            var parallelSelected = new List<int>();
            var parallelChains = new List<int>();
            for (int other = 0; other < items.Count; other++)
            {
                (int otherChain, DimLine otherSource) = items[other];
                if (other == s || ReferenceEquals(before, otherSource) || (before.TraceId > 0 && before.TraceId == otherSource.TraceId))
                {
                    continue;
                }

                if (!GeometryUtils.VectorHelper.IsParallel(before.Direction, otherSource.Direction))
                {
                    continue;
                }

                double maxShiftFt = 0;
                double[] otherAxes = chains[otherChain].AxesMm;
                for (int a = 0; a < otherAxes.Length; a++)
                {
                    maxShiftFt = Math.Max(maxShiftFt, Math.Abs(UnitManager.MmToFoot(chains[otherChain].CalculateShiftMm(a))));
                }

                double driftFt = (maxShiftFt * Math.Abs(otherSource.ShiftNormal.DotProduct(before.Direction))) + 1e-6;
                (double alongMin, double alongMax, _) = otherSource.ProjectInto(before);
                if (alongMax <= before.AlongMin - driftFt || alongMin >= before.AlongMax + driftFt)
                {
                    continue;
                }

                parallelSelected.Add(other);
                parallelChains.Add(otherChain);
            }

            int beforeDepthMm = hadSource ? PlanWallAxes.MeasureShiftDepthMm(before, filteredWalls, _depthSources) : 0;
            states[s] = new(chainIndex, source, before, hadSource, beforeDepthMm, filteredWalls, [.. parallelSelected], [.. parallelChains]);
        }

        return states;
    }

    internal static bool IsRelevantObstacle(DimLine before, PlanWallAxes.Axis wall)
    {
        if (!GeometryUtils.VectorHelper.IsParallel(before.Direction, wall.Direction))
        {
            return false;
        }

        Autodesk.Revit.DB.XYZ end = wall.Start + wall.Direction * wall.Length;
        double u1 = wall.Start.DotProduct(before.Direction);
        double u2 = end.DotProduct(before.Direction);
        return Math.Max(u1, u2) > before.AlongMin && Math.Min(u1, u2) < before.AlongMax;
    }

    private static bool HasMovedParallelNeighbour(ChainDepthState state, int[] axes)
    {
        for (int i = 0; i < state.ParallelChainIndices.Length; i++)
        {
            if (axes[state.ParallelChainIndices[i]] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static DimLine[] BuildRelevantSelected(ChainDepthState state, DimLine[] selected)
    {
        if (state.ParallelSelectedIndices.Length == 0)
        {
            return [];
        }

        var relevant = new DimLine[state.ParallelSelectedIndices.Length];
        for (int i = 0; i < state.ParallelSelectedIndices.Length; i++)
        {
            relevant[i] = selected[state.ParallelSelectedIndices[i]];
        }

        return relevant;
    }

    private (int X, int Faces, FaceDuplicates.Duplicate[] Segments) GetGeometryPair(int a, int b, int[] axes, ChainFact[] facts)
    {
        var key = (a, axes[a], b, axes[b]);
        if (!_pairs.TryGetValue(key, out var pair))
        {
            bool parallel = DimensionAnalysis.IsParallel(facts[a], facts[b]);
            int x = DimensionAnalysis.CountWitnessCrossings(facts[a], facts[b], parallel)
                + DimensionAnalysis.CountWitnessCrossings(facts[b], facts[a], parallel);
            FaceDuplicates.Duplicate[] duplicates = FaceDuplicates.Collect(facts[a], facts[b]);
            _pairs.Add(key, pair = (x, FaceDuplicates.CountFaces(facts[a], facts[b]), duplicates));
        }

        return pair;
    }

    private static ChainFact[] GetFacts(IReadOnlyList<Chain> chains, int[] axes) =>
        [.. chains.Select((chain, i) => chain.GetFactAtAxis(axes[i]))];

    private static (ChainFact[] Chains, HashSet<PlanMeasure> Measures) BuildBaseline(IReadOnlyList<Chain> chains)
    {
        ChainFact[] kept = GetFacts(chains, new int[chains.Count]);
        return (kept, PlanCoverage.CollectMeasuredPairs(kept));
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

    // Outline: line length x reference height H, from the axis at perpMm toward the shift-normal (Sign) side only.
    internal static int CountOutlineObstacleHits(Chain chain, double perpMm)
    {
        ChainFact fact = chain.Fact;
        // 1 mm trim keeps a face at the line end from counting as a hit through float noise.
        if (fact.LengthMm / 2 <= OutlineEndTrimMm)
        {
            return 0;
        }

        double heightFt = chain.Metrics.Height;
        double centerPerpMm = perpMm + (chain.Sign * UnitManager.FootToMm(heightFt) / 2);
        LabelQuad outline = LabelGeometry.CreateDimensionLineQuad(fact.AlongMinMm, fact.AlongMaxMm, centerPerpMm, fact.Dx, fact.Dy, -OutlineEndTrimMm) with { HalfHeight = heightFt / 2 };
        return CountObstacleHits(chain, outline);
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

    private List<LayoutLabel> GetLabelsAtAxis(int chain, int axis)
    {
        if (!_labels.TryGetValue((chain, axis), out List<LayoutLabel>? labels))
        {
            Chain item = chains[chain];
            ChainFact fact = item.GetFactAtAxis(axis);
            labels = fact.Witnesses.Count < 2 ? [] : prepareLabels(fact, item.Metrics, item.Normal);
            _labels.Add((chain, axis), labels);
        }

        return labels;
    }

    private static string FormatNumber(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
