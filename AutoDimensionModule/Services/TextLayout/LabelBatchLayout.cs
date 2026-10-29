using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private readonly record struct StackColumn(LabelCandidate Locked, int MaxRow, int LockedIndex);

    // Профилирование сечений: пер-кандидатные таймеры на горячем пути стоят ~40–50 нс на вызов
    // и завышают собственную метрику, поэтому в Release они скомпилированы в no-op. Секундомеры
    // секций и суммы TakeTotals остаются: их пишет журнал продакшн-прогона.
    internal const bool Profiling =
#if DEBUG
        true;
#else
        false;
#endif

    internal static long Timestamp() => Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

    internal static void AddTiming(ref long ticks, long start) =>
        ticks += Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() - start : 0;

    internal static void AddTiming(ref long ticks, ref int calls, long start)
    {
        AddTiming(ref ticks, start);
        calls += Profiling ? 1 : 0;
    }

    // Диагностика стоимости секций раскладки; [ThreadStatic] — тесты идут параллельно.
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _classifyWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _prepareWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _competingWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _freeWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _placeWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _repairWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _invalidateWatch;
    [ThreadStatic] private static System.Diagnostics.Stopwatch? _totalWatch;
    [ThreadStatic] private static string? _lastTiming = null;
    internal static string LastTiming => _lastTiming ?? "";

    // Суммы по всем раскладкам прогона: один вызов раскладки ничего не говорит о 2000 вызовах поиска.
    [ThreadStatic] private static long _sumLayoutTicks, _sumClassifyTicks, _sumPrepareTicks, _sumCompetingTicks;
    [ThreadStatic] private static long _sumFreeTicks, _sumPlaceTicks, _sumRepairTicks, _sumInvalidateTicks;
    [ThreadStatic] private static long _sumObstacleHits;
    [ThreadStatic] private static int _sumLayouts, _sumLabels, _sumOversized, _sumCandidates, _sumTruncated, _sumTruncatedLabels;

    internal static string TakeTotals()
    {
        static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        string text = $"runs {_sumLayouts} / labels {_sumLabels}, {Ms(_sumLayoutTicks):0} ms: classify {Ms(_sumClassifyTicks):0}, " +
            $"prepare {Ms(_sumPrepareTicks):0}, competing {Ms(_sumCompetingTicks):0}, free {Ms(_sumFreeTicks):0} " +
            $"[obstacle {Ms(ObstacleTicks):0}/{ObstacleCalls}, blocker {Ms(BlockerTicks):0}/{BlockerCalls}, materialize {Ms(MaterializeTicks):0}/{MaterializeCalls}, " +
            $"room {Ms(LabelCandidates.RoomTicks):0}/{LabelCandidates.RoomCalls}, " +
            $"slots {Ms(LabelCandidates.SlotTicks):0}/{LabelCandidates.SlotCalls}, sort {Ms(LabelCandidates.SortTicks):0}, " +
            $"create {Ms(LabelCandidates.CreateTicks):0}, key {Ms(LabelCandidates.KeyTicks):0}/{LabelCandidates.KeyCalls}], " +
            $"place {Ms(_sumPlaceTicks):0} (repair {Ms(_sumRepairTicks):0}), invalidate {Ms(_sumInvalidateTicks):0}; " +
            $"oversized {_sumOversized}, obstacle hits {_sumObstacleHits}, candidates {_sumCandidates}; " +
            $"truncated {_sumTruncated}/labels {_sumTruncatedLabels}";
        _sumLayoutTicks = _sumClassifyTicks = _sumPrepareTicks = _sumCompetingTicks = 0;
        _sumFreeTicks = _sumPlaceTicks = _sumRepairTicks = _sumInvalidateTicks = 0;
        _sumObstacleHits = 0;
        _sumLayouts = _sumLabels = _sumOversized = _sumCandidates = 0;
        _sumTruncated = _sumTruncatedLabels = 0;
        ObstacleTicks = BlockerTicks = MaterializeTicks = 0;
        ObstacleCalls = BlockerCalls = MaterializeCalls = 0;
        LabelCandidates.RoomTicks = 0;
        LabelCandidates.RoomCalls = 0;
        LabelCandidates.SlotTicks = LabelCandidates.SortTicks = LabelCandidates.CreateTicks = LabelCandidates.KeyTicks = 0;
        LabelCandidates.SlotCalls = LabelCandidates.KeyCalls = 0;
        return text;
    }

    // net48: в BCL нет ReferenceEqualityComparer.
    private sealed class SameCandidate : IEqualityComparer<LabelCandidate>
    {
        internal static readonly SameCandidate Instance = new();

        public bool Equals(LabelCandidate? left, LabelCandidate? right) => ReferenceEquals(left, right);

        public int GetHashCode(LabelCandidate candidate) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(candidate);
    }

    // Снимок свободных кандидатов подписи: при сдвиге одной подписи перепроверяются только кандидаты рядом.
    private sealed class FreeCountState
    {
        internal LabelCandidate[] Candidates = [];
        internal bool[] Eligible = [];
        internal bool[] Free = [];
        // Огибающая с допуском нужна только для отбора кандидатов рядом с изменившейся позицией.
        internal XyBox[] Reaches = [];
        internal int Count;
    }

    internal sealed class CandidateCache
    {
        private const int MaxCandidates = 100000;
        private readonly Dictionary<(LayoutLabel Label, LabelRole Role), (LabelCandidate[] Candidates, int Count)> _entries = [];
        private int _count;

        internal LabelCandidate[] Get(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate> created, out int count)
        {
            var key = (label, role);
            if (_entries.TryGetValue(key, out var cached))
            {
                count = cached.Count;
                return cached.Candidates;
            }

            LabelCandidate[] candidates = [.. LabelCandidates.EnumerateCandidates(label, role, created)];
            count = created.Count;
            if (_count + candidates.Length <= MaxCandidates)
            {
                _entries.Add(key, (candidates, count));
                _count += candidates.Length;
            }
            return candidates;
        }
    }

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, LabelRole[] roles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> indexes, CandidateCache? cache)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly LabelRole[] Roles = roles;
        internal readonly CandidateCache? Cache = cache;
        internal readonly LabelTrace[] Traces = [.. labels.Select(static _ => new LabelTrace())];
        internal readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes = indexes;
        internal readonly Dictionary<LabelSlotKey, LabelCandidate>[] Created = new Dictionary<LabelSlotKey, LabelCandidate>[labels.Count];
        internal readonly LabelCandidate[]?[] Candidates = new LabelCandidate[labels.Count][];
        internal readonly int[] CandidateCounts = new int[labels.Count];
        // Огибающая кандидата не меняется; проверки пересечений запрашивают её многократно.
        internal readonly Dictionary<LabelCandidate, XyBox> Envelopes = new(SameCandidate.Instance);
        internal readonly Dictionary<int, StackColumn> StackColumns = [];
        internal readonly Dictionary<int, int[]> EdgeAnchors = [];
        internal readonly HashSet<int> ChainEdges = [];
        // Статические препятствия метки не меняются за раскладку: результат проверки кешируется по экземпляру кандидата.
        internal readonly Dictionary<LabelCandidate, bool> ObstacleClear = new(SameCandidate.Instance);
        internal long ObstacleHits;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
        internal int Processed;
        // Окончательно неразмещаемые: и подпись, и её пара уже обработаны, но места нет; счётчик не убывает.
        internal readonly bool[] Permanent = new bool[labels.Count];
        internal int PermanentUnresolved;
        internal readonly FreeCountState?[] FreeStates = new FreeCountState[labels.Count];

        internal XyBox EnvelopeOf(LabelCandidate candidate)
        {
            if (Envelopes.TryGetValue(candidate, out XyBox known))
            {
                return known;
            }

            XyBox envelope = candidate.Envelope;
            Envelopes.Add(candidate, envelope);
            return envelope;
        }
    }

    internal static LabelLayoutResult ArrangeLabels(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex>? indexes = null, bool reuseFreeCounts = true, int abortUnresolved = int.MaxValue, CandidateCache? cache = null)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        _totalWatch ??= new System.Diagnostics.Stopwatch();
        _classifyWatch ??= new System.Diagnostics.Stopwatch();
        _prepareWatch ??= new System.Diagnostics.Stopwatch();
        _competingWatch ??= new System.Diagnostics.Stopwatch();
        _freeWatch ??= new System.Diagnostics.Stopwatch();
        _placeWatch ??= new System.Diagnostics.Stopwatch();
        _repairWatch ??= new System.Diagnostics.Stopwatch();
        _invalidateWatch ??= new System.Diagnostics.Stopwatch();
        System.Diagnostics.Stopwatch[] watches = [_totalWatch, _classifyWatch, _prepareWatch, _competingWatch, _freeWatch, _placeWatch, _repairWatch, _invalidateWatch];
        foreach (System.Diagnostics.Stopwatch watch in watches)
        {
            watch.Reset();
        }

        _totalWatch.Start();
        _classifyWatch.Start();
        LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
        LayoutLabel[] released = [.. labels.Select((label, i) => roles[i].IgnoresRoom ? label with { StaysInRoom = LayoutLabel.AnyPoint } : label)];
        _classifyWatch.Stop();
        var batch = new Batch(released, obstacles, roles, indexes ?? [], cache);
        _prepareWatch.Start();
        PrepareBatch(batch);
        _prepareWatch.Stop();
        bool truncated = ArrangeBatch(batch, reuseFreeCounts, abortUnresolved);
        LabelLayoutResult result = truncated
            ? new LabelLayoutResult([], batch.PermanentUnresolved) { Truncated = true }
            : BuildResult(batch);
        _totalWatch.Stop();
#if DEBUG
        _lastTiming = $"layout {_totalWatch.Elapsed.TotalMilliseconds:0} ms: classify {_classifyWatch.Elapsed.TotalMilliseconds:0}, prepare {_prepareWatch.Elapsed.TotalMilliseconds:0}, " +
            $"competing {_competingWatch.Elapsed.TotalMilliseconds:0}, free {_freeWatch.Elapsed.TotalMilliseconds:0}, place {_placeWatch.Elapsed.TotalMilliseconds:0} " +
            $"(repair {_repairWatch.Elapsed.TotalMilliseconds:0}), invalidate {_invalidateWatch.Elapsed.TotalMilliseconds:0}";
#endif
        _sumLayouts++;
        _sumLabels += labels.Count;
        if (truncated)
        {
            _sumTruncated++;
            _sumTruncatedLabels += batch.Processed;
        }
        _sumLayoutTicks += _totalWatch.ElapsedTicks;
        _sumClassifyTicks += _classifyWatch.ElapsedTicks;
        _sumPrepareTicks += _prepareWatch.ElapsedTicks;
        _sumCompetingTicks += _competingWatch.ElapsedTicks;
        _sumFreeTicks += _freeWatch.ElapsedTicks;
        _sumPlaceTicks += _placeWatch.ElapsedTicks;
        _sumRepairTicks += _repairWatch.ElapsedTicks;
        _sumInvalidateTicks += _invalidateWatch.ElapsedTicks;
        _sumObstacleHits += batch.ObstacleHits;
        _sumOversized += batch.OversizedObstacleCount;
        _sumCandidates += result.CandidateCount;
        return result;
    }

    private static void PrepareBatch(Batch batch)
    {
        foreach (var chain in Enumerable.Range(0, batch.Labels.Count).GroupBy(i => batch.Labels[i].ChainId))
        {
            int[] sequence = [.. chain.OrderBy(i => batch.Labels[i].Sequence)];
            if (sequence.Length < 2)
            {
                continue;
            }

            batch.ChainEdges.Add(sequence[0]);
            batch.ChainEdges.Add(sequence[^1]);
            if (!LabelClassifier.FitsOnSegment(batch.Labels[sequence[1]]))
            {
                batch.EdgeAnchors[sequence[1]] = [sequence[0]];
            }

            if (!LabelClassifier.FitsOnSegment(batch.Labels[sequence[^2]]))
            {
                batch.EdgeAnchors.TryGetValue(sequence[^2], out int[]? anchors);
                batch.EdgeAnchors[sequence[^2]] = [.. anchors ?? [], sequence[^1]];
            }
        }

        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.CreateDefaultCandidate(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<LabelSlotKey, LabelCandidate> { { LabelSlotKey.Of(staff), staff } };
            batch.Traces[i].Role = batch.Roles[i];
        }

        BuildObstacleIndexes(batch);
    }

    private static void BuildObstacleIndexes(Batch batch)
    {
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            var boxes = batch.Obstacles[i];
            if (batch.Indexes.ContainsKey(boxes))
            {
                continue;
            }

            var index = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[i].Height));
            for (int j = 0; j < boxes.Count; j++)
            {
                index.Add(j, boxes[j].Bounds);
            }

            batch.Indexes.Add(boxes, index);
            batch.OversizedObstacleCount += index.OversizedCount;
        }
    }

    private static bool IsObstacleClear(Batch batch, int labelIndex, LabelCandidate candidate)
    {
        if (batch.ObstacleClear.TryGetValue(candidate, out bool known))
        {
            return known;
        }

        var boxes = batch.Obstacles[labelIndex];
        var search = new ObstacleClearSearch { Batch = batch, Boxes = boxes, Frame = candidate.Frame, Clear = true };
        batch.Indexes[boxes].Visit(candidate.Box, ref search);
        batch.ObstacleClear[candidate] = search.Clear;
        return search.Clear;
    }

    private struct ObstacleClearSearch : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal IReadOnlyList<LabelQuad> Boxes;
        internal LabelQuad Frame;
        internal bool Clear;

        public bool Visit(int id, XyBox box)
        {
            if (!Boxes[id].Intersects(Frame))
            {
                return true;
            }

            Batch.ObstacleHits++;
            Clear = false;
            return false;
        }
    }

    private static bool ArrangeBatch(Batch batch, bool reuseFreeCounts, int abortUnresolved)
    {
        int[] order = [.. Enumerable.Range(0, batch.Labels.Count)];

        Array.Sort(order, (left, right) =>
        {
            int fit = LabelClassifier.FitsOnSegment(batch.Labels[right]).CompareTo(LabelClassifier.FitsOnSegment(batch.Labels[left]));
            if (fit != 0)
            {
                return fit;
            }

            LabelRole l = batch.Roles[left], r = batch.Roles[right];
            int edge = (r.IgnoresRoom && r.Kind == LabelKind.LineShort).CompareTo(l.IgnoresRoom && l.Kind == LabelKind.LineShort);
            if (edge != 0)
            {
                return edge;
            }

            int chain = batch.Labels[left].ChainId.CompareTo(batch.Labels[right].ChainId);
            if (chain != 0)
            {
                return chain;
            }

            int chainEdge = batch.ChainEdges.Contains(right).CompareTo(batch.ChainEdges.Contains(left));
            if (chainEdge != 0)
            {
                return chainEdge;
            }

            int edgeNeighbor = batch.EdgeAnchors.ContainsKey(right).CompareTo(batch.EdgeAnchors.ContainsKey(left));
            if (edgeNeighbor != 0)
            {
                return edgeNeighbor;
            }

            bool leftBack = batch.Roles[left].AlongPreference == AlongDirection.Negative;
            bool rightBack = batch.Roles[right].AlongPreference == AlongDirection.Negative;
            int direction = leftBack.CompareTo(rightBack);
            if (direction != 0)
            {
                return direction;
            }

            int sequence = leftBack
                ? batch.Labels[left].Sequence.CompareTo(batch.Labels[right].Sequence)
                : batch.Labels[right].Sequence.CompareTo(batch.Labels[left].Sequence);
            return sequence != 0 ? sequence : left.CompareTo(right);
        });

        var placed = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height));
        var done = new bool[order.Length];
        _competingWatch!.Start();
        var (competing, _, _) = FindCompetingLabels(batch);
        var freeCountIndex = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height));
        List<int>[] freeCountDependents = FindFreeCountDependents(batch);
        ILookup<int, int> stackGroups = Enumerable.Range(0, batch.Labels.Count)
            .Where(i => batch.Roles[i].StackGroupId != 0).ToLookup(i => batch.Roles[i].StackGroupId);
        _competingWatch.Stop();
        int[] freeCounts = [.. Enumerable.Repeat(-1, order.Length)];
        var previous = new LabelCandidate?[order.Length];
        var visited = new int[order.Length];
        int visitStamp = 0;
        while (batch.Processed < order.Length)
        {
            int first = -1, fewest = int.MaxValue;
            foreach (int i in order)
            {
                if (done[i] || !AnchorsReady(batch, i, done))
                {
                    continue;
                }

                if (!competing[i])
                {
                    first = i;
                    break;
                }

                if (!reuseFreeCounts || freeCounts[i] < 0)
                {
                    _freeWatch!.Start();
                    CountFreeCandidates(batch, i, placed, freeCountIndex, freeCounts);
                    _freeWatch.Stop();
                }

                if (freeCounts[i] < fewest)
                {
                    first = i;
                    fewest = freeCounts[i];
                }
            }

            // A two-short chain has mutual edge anchors; its first anchor follows the original total order.
            if (first < 0)
            {
                first = Array.Find(order, i => !done[i]);
            }

            _placeWatch!.Start();
            PlaceNextLabel(batch, first, placed, done);
            _placeWatch.Stop();
            if (abortUnresolved != int.MaxValue)
            {
                CountPermanent(batch, first, done);
                int partner = batch.Roles[first].GroupPartnerIndex;
                if (partner >= 0)
                {
                    CountPermanent(batch, partner, done);
                }

                // U — первый критерий PlanKey; окончательно неразмещаемых уже не станет меньше, чем у лучшего плана.
                if (batch.PermanentUnresolved > abortUnresolved)
                {
                    return true;
                }
            }
            freeCountIndex.Remove(first);
            _invalidateWatch!.Start();
            for (int i = 0; i < previous.Length; i++)
            {
                if (ReferenceEquals(previous[i], batch.Placements[i]) && i != first)
                {
                    continue;
                }

                // Removal can free a candidate just as insertion can block it; unresolved labels occupy their default.
                LabelCandidate oldPlacement = previous[i] ?? batch.Defaults[i];
                LabelCandidate newPlacement = batch.Placements[i] ?? batch.Defaults[i];
                if (reuseFreeCounts)
                {
                    if (++visitStamp == int.MaxValue)
                    {
                        Array.Clear(visited, 0, visited.Length);
                        visitStamp = 1;
                    }
                    var update = new FreeCountUpdate
                    {
                        Batch = batch,
                        FreeCounts = freeCounts,
                        OldPlacement = oldPlacement,
                        NewPlacement = newPlacement,
                        Placed = placed,
                        Visited = visited,
                        Stamp = visitStamp,
                    };
                    freeCountIndex.Visit(oldPlacement.Envelope, ref update);
                    freeCountIndex.Visit(newPlacement.Envelope, ref update);
                }
                else
                {
                    freeCountIndex.Visit(oldPlacement.Envelope, neighbor => freeCounts[neighbor] = -1);
                    freeCountIndex.Visit(newPlacement.Envelope, neighbor => freeCounts[neighbor] = -1);
                }

                foreach (int dependent in freeCountDependents[i])
                {
                    freeCounts[dependent] = -1;
                }
                int group = batch.Roles[i].StackGroupId;
                if (group != 0)
                {
                    foreach (int dependent in stackGroups[group])
                    {
                        freeCounts[dependent] = -1;
                    }
                }
                previous[i] = batch.Placements[i];
            }

            _invalidateWatch.Stop();
        }

        return false;
    }

    private static void CountFreeCandidates(Batch batch, int i, PlanXyIndex placed, PlanXyIndex freeCountIndex, int[] freeCounts)
    {
        long materializeStart = Timestamp();
        if (batch.Candidates[i] is null)
        {
            batch.Candidates[i] = batch.Cache is { } cache
                ? cache.Get(batch.Labels[i], batch.Roles[i], batch.Created[i], out batch.CandidateCounts[i])
                : [.. LabelCandidates.EnumerateCandidates(batch.Labels[i], batch.Roles[i], batch.Created[i])];
        }
        AddTiming(ref MaterializeTicks, ref MaterializeCalls, materializeStart);
        var positions = new HashSet<LabelPoint>();
        var candidates = new List<LabelCandidate>();
        var eligible = new List<bool>();
        var free = new List<bool>();
        var reaches = new List<XyBox>();
        double tolerance = LabelLayoutConfig.GeometryTolerance;
        XyBox? candidateReach = null;
        foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i))
        {
            candidateReach = candidateReach?.Union(candidate.Envelope) ?? candidate.Envelope;
            reaches.Add(batch.EnvelopeOf(candidate).Expand(tolerance));
            bool fits = positions.Add(candidate.Position) && HasNeighborGap(batch, i, candidate);
            candidates.Add(candidate);
            eligible.Add(fits);
            free.Add(fits && IsCandidateFree(batch, i, candidate, placed));
        }

        var state = new FreeCountState { Candidates = [.. candidates], Eligible = [.. eligible], Free = [.. free], Reaches = [.. reaches] };
        state.Count = state.Free.Count(static value => value);
        batch.FreeStates[i] = state;
        freeCounts[i] = state.Count;
        freeCountIndex.Remove(i);
        if (candidateReach is { } reach)
        {
            freeCountIndex.Add(i, reach.Expand(LabelLayoutConfig.GeometryTolerance));
        }
    }

    // Перепроверяются только кандидаты, чья огибающая пересекает старую или новую позицию изменившейся подписи.
    private static void UpdateFreeCount(Batch batch, int i, int[] freeCounts, LabelCandidate oldPlacement, LabelCandidate newPlacement, PlanXyIndex placed)
    {
        if (freeCounts[i] < 0 || batch.FreeStates[i] is not FreeCountState state)
        {
            return;
        }

        XyBox oldEnvelope = oldPlacement.Envelope;
        XyBox newEnvelope = newPlacement.Envelope;
        for (int k = 0; k < state.Candidates.Length; k++)
        {
            if (!state.Eligible[k])
            {
                continue;
            }

            XyBox reach = state.Reaches[k];
            if (!reach.Intersects(state.Free[k] ? newEnvelope : oldEnvelope))
            {
                continue;
            }

            LabelCandidate candidate = state.Candidates[k];
            // Свободный кандидат мог быть занят только новой позицией: старая не конфликтовала с ним,
            // иначе он не был бы свободен. Занятому нужен полный пересчёт: он мог освободиться.
            bool free = state.Free[k]
                ? !LabelGeometry.Conflicts(candidate, newPlacement, batch.EnvelopeOf(candidate), newEnvelope)
                : IsCandidateFree(batch, i, candidate, placed);
            if (free == state.Free[k])
            {
                continue;
            }

            state.Free[k] = free;
            state.Count += free ? 1 : -1;
        }

        freeCounts[i] = state.Count;
    }

    private struct FreeCountUpdate : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal int[] FreeCounts;
        internal LabelCandidate OldPlacement;
        internal LabelCandidate NewPlacement;
        internal PlanXyIndex Placed;
        internal int[] Visited;
        internal int Stamp;

        public bool Visit(int id, XyBox box)
        {
            if (Visited[id] == Stamp)
            {
                return true;
            }
            Visited[id] = Stamp;
            UpdateFreeCount(Batch, id, FreeCounts, OldPlacement, NewPlacement, Placed);
            return true;
        }
    }

    // Подпись можно попытаться пристроить только к её паре; после обработки обеих она уже не разместится.
    private static void CountPermanent(Batch batch, int i, bool[] done)
    {
        if (!done[i] || batch.Permanent[i] || batch.Placements[i] is not null)
        {
            return;
        }

        int partner = batch.Roles[i].GroupPartnerIndex;
        if (partner >= 0 && !done[partner])
        {
            return;
        }

        batch.Permanent[i] = true;
        batch.PermanentUnresolved++;
    }

    private static List<int>[] FindFreeCountDependents(Batch batch)
    {
        List<int>[] dependents = [.. batch.Labels.Select(static _ => new List<int>())];
        for (int i = 0; i < batch.Labels.Count; i++)
        {
            if (batch.EdgeAnchors.TryGetValue(i, out int[]? anchors))
            {
                foreach (int anchor in anchors)
                {
                    dependents[anchor].Add(i);
                }
            }

            LabelRole role = batch.Roles[i];
            if (role.LineNeighborIndex >= 0)
            {
                dependents[role.LineNeighborIndex].Add(i);
            }
            if (role.GroupPartnerIndex >= 0)
            {
                dependents[role.GroupPartnerIndex].Add(i);
                dependents[i].Add(role.GroupPartnerIndex);
            }
        }

        return dependents;
    }

    private static (bool[] Competing, XyBox[] Reaches, PlanXyIndex Index) FindCompetingLabels(Batch batch)
    {
        var bounds = new XyBox[batch.Labels.Count];
        foreach (var chain in Enumerable.Range(0, batch.Labels.Count).GroupBy(i => batch.Labels[i].ChainId))
        {
            XyBox reach = batch.Defaults[chain.First()].Envelope;
            double margin = 0;
            foreach (int i in chain)
            {
                LayoutLabel label = batch.Labels[i];
                reach = reach.Union(batch.Defaults[i].Envelope).Union(XyBox.Around(label.Origin.X, label.Origin.Y, 0));
                // A column inherits one own along shift, at most one herringbone pitch per row, and an edge's position.
                double along = LabelLayoutConfig.CalculateAlongOffset(LabelLayoutConfig.MaxAlongSteps, label.Height, label.AlongPitch)
                    + (LabelLayoutConfig.MaxRows * label.AlongPitch);
                double row = LabelLayoutConfig.CalculateRowOffset(LabelLayoutConfig.MaxRows, label.Height, label.RowPitch);
                margin = Math.Max(margin, along + row + label.Width + label.Height);
            }

            foreach (int i in chain)
            {
                bounds[i] = reach.Expand(margin);
            }
        }

        var index = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height));
        for (int i = 0; i < bounds.Length; i++)
        {
            index.Add(i, bounds[i]);
        }

        var competing = new bool[bounds.Length];
        for (int i = 0; i < bounds.Length; i++)
        {
            int current = i;
            competing[i] = !index.Visit(bounds[i], other => other == current);
        }

        return (competing, bounds, index);
    }

    private static bool AnchorsReady(Batch batch, int i, bool[] done)
    {
        if (batch.EdgeAnchors.TryGetValue(i, out int[]? anchors) && anchors.Any(anchor => !done[anchor]))
        {
            return false;
        }

        LabelRole role = batch.Roles[i];
        if (role.LineNeighborIndex >= 0 && !done[role.LineNeighborIndex])
        {
            return false;
        }

        int partner = role.GroupPartnerIndex;
        return partner < 0 || done[partner] || batch.ChainEdges.Contains(i) || batch.EdgeAnchors.ContainsKey(i)
            || batch.Labels[partner].Length <= batch.Labels[i].Length + LabelLayoutConfig.GeometryTolerance;
    }

    private static void PlaceNextLabel(Batch batch, int i, PlanXyIndex placed, bool[] done)
    {
        if (done[i])
        {
            return;
        }

        done[i] = true;
        batch.Traces[i].Rank = batch.Processed++;
        bool followsEdge = TryPlaceMovedEdge(batch, i, out _, out LabelCandidate edge);
        if (!followsEdge && TrySwapColumn(batch, i, placed))
        {
            return;
        }

        LabelCandidate? movedEdge = followsEdge ? edge : null;
        PlaceLabel(batch, i, placed, movedEdge);
        if (batch.Placements[i] is null)
        {
            _repairWatch!.Start();
            TryRepairPlacement(batch, i, placed);
            _repairWatch.Stop();
        }

        if (batch.Placements[i] is null && LabelClassifier.FitsOnSegment(batch.Labels[i]))
        {
            batch.Placements[i] = batch.Defaults[i];
        }
        int partner = followsEdge ? -1 : batch.Roles[i].GroupPartnerIndex;
        bool partnerDone = partner >= 0 && done[partner];
        if (batch.Placements[i] is { } chosen)
        {
            placed.Add(i, chosen.Envelope);
            RecordColumnPlacement(batch, i, chosen);
            if (partnerDone && batch.Placements[partner] is null && !TryPlaceMovedEdge(batch, partner, out _, out _))
            {
                placed.Remove(partner);
                if (!TryPlaceBeside(batch, partner, chosen, placed))
                {
                    placed.Add(partner, batch.Defaults[partner].Envelope);
                }
            }
        }
        else if (!(partnerDone && batch.Placements[partner] is { } anchor && TryPlaceBeside(batch, i, anchor, placed)))
        {
            placed.Add(i, batch.Defaults[i].Envelope);
        }
    }

    private static bool TryPlaceBeside(Batch batch, int i, LabelCandidate anchor, PlanXyIndex placed)
    {
        LayoutLabel label = batch.Labels[i];
        for (int row = Math.Max(1, anchor.Row + 1); row <= LabelLayoutConfig.MaxRows; row++)
        {
            IEnumerable<LabelCandidate> candidates = LabelLayoutConfig.UsesHerringbone(label.CharCount)
                ? LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row)
                : [LabelCandidates.CreateColumnCandidate(label, anchor, row)];
            foreach (LabelCandidate candidate in candidates)
            {
                if (candidate.OutOfRoom <= anchor.OutOfRoom && TryAcceptCandidate(batch, i, candidate, placed))
                {
                    placed.Add(i, candidate.Envelope);
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryPlaceMovedEdge(Batch batch, int i, out int edgeIndex, out LabelCandidate edge)
    {
        if (batch.EdgeAnchors.TryGetValue(i, out int[]? anchors))
        {
            foreach (int anchor in anchors)
            {
                if (batch.Placements[anchor] is { Row: 0 } moved
                    && Math.Abs(moved.AlongShift) > LabelLayoutConfig.GeometryTolerance)
                {
                    edgeIndex = anchor;
                    edge = moved;
                    return true;
                }
            }
        }

        edgeIndex = -1;
        edge = null!;
        return false;
    }

    private static void PlaceLabel(Batch batch, int i, PlanXyIndex placed, LabelCandidate? edge)
    {
        if (edge is not null)
        {
            LayoutLabel label = batch.Labels[i];
            double shift = (edge.Position - label.DefaultPosition).Dot(label.Along);
            batch.Traces[i].Role = batch.Roles[i] with { Preferred = shift < 0 ? AlongDirection.Negative : AlongDirection.Positive };
        }

        foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i))
        {
            if (TryAcceptCandidate(batch, i, candidate, placed))
            {
                return;
            }
        }
    }

    private static IEnumerable<LabelCandidate> EnumeratePlacementCandidates(Batch batch, int i, bool cache = true)
    {
        LayoutLabel label = batch.Labels[i];
        if (TryPlaceMovedEdge(batch, i, out int edgeIndex, out LabelCandidate edge))
        {
            double shift = (edge.Position - label.DefaultPosition).Dot(label.Along);
            LabelCandidate anchor = edge with { AlongShift = shift };
            for (int row = 1; row <= LabelLayoutConfig.MaxRows; row++)
            {
                IEnumerable<LabelCandidate> above = label.CharCount == batch.Labels[edgeIndex].CharCount
                    ? [LabelCandidates.CreateColumnCandidate(label, anchor, row)]
                    : LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row).Skip(1);
                foreach (LabelCandidate candidate in above)
                {
                    if (candidate.AlongShift * shift >= 0)
                    {
                        yield return candidate;
                    }
                }
            }

            yield break;
        }

        IEnumerable<LabelCandidate> own = batch.Candidates[i] ?? LabelCandidates.EnumerateCandidates(label, batch.Roles[i], cache ? batch.Created[i] : null);
        IEnumerable<LabelCandidate> candidates = LabelClassifier.FitsOnSegment(label)
            ? own
            : PrioritizeInRoomCandidates(EnumerateColumnCandidates(batch, i), own);
        foreach (LabelCandidate candidate in candidates)
        {
            yield return candidate;
        }
    }

    private static IEnumerable<LabelCandidate> PrioritizeInRoomCandidates(List<LabelCandidate> column, IEnumerable<LabelCandidate> own)
    {
        foreach (LabelCandidate candidate in EnumerateColumnCandidatesByRoom(column, outside: false))
        {
            yield return candidate;
        }

        bool outside = false;
        foreach (LabelCandidate candidate in own)
        {
            if (!outside && candidate.OutOfRoom != 0)
            {
                outside = true;
                foreach (LabelCandidate stacked in EnumerateColumnCandidatesByRoom(column, outside: true))
                {
                    yield return stacked;
                }
            }

            yield return candidate;
        }

        if (!outside)
        {
            foreach (LabelCandidate stacked in EnumerateColumnCandidatesByRoom(column, outside: true))
            {
                yield return stacked;
            }
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateColumnCandidatesByRoom(List<LabelCandidate> column, bool outside)
    {
        for (int i = 0; i < column.Count; i++)
        {
            if ((column[i].OutOfRoom != 0) == outside)
            {
                yield return column[i];
            }
        }
    }

    private static List<LabelCandidate> EnumerateColumnCandidates(Batch batch, int i)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0 || !batch.StackColumns.TryGetValue(group, out StackColumn column))
        {
            return [];
        }

        LayoutLabel label = batch.Labels[i];
        var candidates = new List<LabelCandidate>();
        for (int row = column.MaxRow + 1; row <= LabelLayoutConfig.MaxRows; row++)
        {
            if (LabelLayoutConfig.UsesHerringbone(label.CharCount))
            {
                candidates.AddRange(LabelCandidates.EnumerateHerringboneCandidates(label, column.Locked, row));
            }
            else
            {
                candidates.Add(LabelCandidates.CreateColumnCandidate(label, column.Locked, row));
            }
        }

        return candidates;
    }

    private static bool TrySwapColumn(Batch batch, int i, PlanXyIndex placed)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0
            || !batch.StackColumns.TryGetValue(group, out StackColumn column)
            || column.Locked.Row < 1
            || column.MaxRow != column.Locked.Row
            || column.MaxRow >= LabelLayoutConfig.MaxRows
            || EnumerateColumnCandidates(batch, i).Any(candidate => IsCandidateFree(batch, i, candidate, placed)))
        {
            return false;
        }

        int j = column.LockedIndex;
        LabelCandidate old = column.Locked;
        placed.Remove(j);
        foreach (LabelCandidate near in CanSwapNearColumn(batch.Labels[i], old))
        {
            LabelCandidate far = LabelCandidates.CreateColumnCandidate(batch.Labels[j], near, old.Row + 1);
            if (near.OutOfRoom > old.OutOfRoom || far.OutOfRoom > old.OutOfRoom || !IsCandidateFree(batch, i, near, placed))
            {
                continue;
            }

            placed.Add(i, near.Envelope);
            batch.Placements[i] = near;
            if (IsCandidateFree(batch, j, far, placed))
            {
                placed.Add(j, far.Envelope);
                batch.Placements[j] = far;
                batch.StackColumns[group] = new StackColumn(near, far.Row, i);
                batch.Traces[i].SwappedWith = j;
                batch.Traces[j].SwappedWith = i;
                return true;
            }

            placed.Remove(i);
            batch.Placements[i] = null;
        }

        placed.Add(j, old.Envelope);
        return false;
    }

    private static IEnumerable<LabelCandidate> CanSwapNearColumn(LayoutLabel label, LabelCandidate locked) =>
        LabelLayoutConfig.UsesHerringbone(label.CharCount)
            ? LabelCandidates.EnumerateHerringboneCandidates(label, locked, locked.Row)
            : [LabelCandidates.CreateColumnCandidate(label, locked, locked.Row)];

    [ThreadStatic] internal static long ObstacleTicks, BlockerTicks;
    [ThreadStatic] internal static long MaterializeTicks;
    [ThreadStatic] internal static int ObstacleCalls, BlockerCalls, MaterializeCalls;

    private static bool IsCandidateFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        long start = Timestamp();
        bool clear = IsObstacleClear(batch, i, candidate);
        AddTiming(ref ObstacleTicks, ref ObstacleCalls, start);
        if (!clear)
        {
            return false;
        }

        start = Timestamp();
        int blocker = FindPlacedBlocker(batch, candidate, placed);
        AddTiming(ref BlockerTicks, ref BlockerCalls, start);
        return blocker < 0;
    }

    private static bool TryRepairPlacement(Batch batch, int i, PlanXyIndex placed)
    {
        foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i, cache: false))
        {
            if (!IsObstacleClear(batch, i, candidate))
            {
                continue;
            }

            int blocker = FindPlacedBlocker(batch, candidate, placed);
            if (blocker < 0 || batch.Placements[blocker] is not { } old || HasPlacedDependents(batch, blocker)
                || FindPlacedBlocker(batch, candidate, placed, blocker) >= 0)
            {
                continue;
            }

            foreach (LabelCandidate alternative in EnumeratePlacementCandidates(batch, blocker, cache: false))
            {
                if (alternative.CandidateKey == old.CandidateKey || !IsObstacleClear(batch, blocker, alternative)
                    || !HasNeighborGap(batch, blocker, alternative)
                    || LabelGeometry.Conflicts(candidate, alternative)
                    || FindPlacedBlocker(batch, alternative, placed, blocker) >= 0)
                {
                    continue;
                }

                batch.Placements[blocker] = alternative;
                bool valid = HasNeighborGap(batch, i, candidate);
                for (int j = 0; valid && j < batch.Labels.Count; j++)
                {
                    if (batch.Roles[j].LineNeighborIndex == blocker && batch.Placements[j] is { } neighbor)
                    {
                        valid = HasNeighborGap(batch, j, neighbor);
                    }
                }

                batch.Placements[blocker] = old;
                if (!valid)
                {
                    continue;
                }

                placed.Remove(blocker);
                placed.Add(blocker, alternative.Envelope);
                batch.Placements[blocker] = alternative;
                batch.Placements[i] = candidate;
                int group = batch.Roles[blocker].StackGroupId;
                if (group != 0)
                {
                    batch.StackColumns[group] = new StackColumn(alternative, alternative.Row, blocker);
                }

                batch.Traces[i].SwappedWith = blocker;
                batch.Traces[blocker].SwappedWith = i;
                return true;
            }
        }

        return false;
    }

    private static bool HasPlacedDependents(Batch batch, int i)
    {
        int group = batch.Roles[i].StackGroupId;
        for (int j = 0; j < batch.Labels.Count; j++)
        {
            if (j == i || batch.Placements[j] is null)
            {
                continue;
            }

            if ((group != 0 && batch.Roles[j].StackGroupId == group)
                || batch.Roles[i].GroupPartnerIndex == j
                || (batch.EdgeAnchors.TryGetValue(j, out int[]? anchors) && anchors.Contains(i)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNeighborGap(Batch batch, int i, LabelCandidate candidate) =>
        HasNeighborGap(batch.Labels, batch.Roles, batch.Placements, i, candidate);

    internal static bool HasNeighborGap(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelRole> roles, IReadOnlyList<LabelCandidate?> placements, int i, LabelCandidate candidate)
    {
        LabelRole role = roles[i];
        if (candidate.Row != 0 || role.LineNeighborIndex < 0 || placements[role.LineNeighborIndex] is not { } neighbor)
        {
            return true;
        }

        double direction = role.LineDirections == AlongDirection.Positive ? 1 : -1;
        double gap = (neighbor.Frame.Center - candidate.Frame.Center).Dot(labels[i].Along) * direction;
        return gap + LabelLayoutConfig.GeometryTolerance >= candidate.Frame.HalfWidth + neighbor.Frame.HalfWidth;
    }

    private static void RecordColumnPlacement(Batch batch, int i, LabelCandidate chosen)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0)
        {
            return;
        }

        if (!batch.StackColumns.TryGetValue(group, out StackColumn column))
        {
            batch.StackColumns[group] = new StackColumn(chosen, chosen.Row, i);
            return;
        }

        LayoutLabel label = batch.Labels[i];
        double alongSlack = LabelLayoutConfig.UsesHerringbone(label.CharCount)
            ? label.AlongPitch + LabelLayoutConfig.GeometryTolerance
            : LabelLayoutConfig.GeometryTolerance;
        if (column.Locked.Side == chosen.Side
            && Math.Abs(column.Locked.AlongShift - chosen.AlongShift) <= alongSlack)
        {
            batch.StackColumns[group] = column with { MaxRow = Math.Max(column.MaxRow, chosen.Row) };
        }
    }

    private static bool TryAcceptCandidate(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        LabelTrace trace = batch.Traces[i];
        LabelRole role = batch.Roles[i];
        if (!HasNeighborGap(batch, i, candidate))
        {
            trace.RecordRejection(candidate, role.LineNeighborIndex);
            return false;
        }

        if (!IsObstacleClear(batch, i, candidate))
        {
            trace.RecordRejection(candidate, -1);
            return false;
        }

        int blocker = FindPlacedBlocker(batch, candidate, placed);
        if (blocker >= 0)
        {
            trace.RecordRejection(candidate, blocker, batch.Labels[blocker].ChainId != batch.Labels[i].ChainId);
            return false;
        }

        batch.Placements[i] = candidate;
        return true;
    }

    private static int FindPlacedBlocker(Batch batch, LabelCandidate candidate, PlanXyIndex placed, int ignored = -1)
    {
        XyBox candidateEnvelope = batch.EnvelopeOf(candidate);
        XyBox reach = candidateEnvelope.Expand(LabelLayoutConfig.GeometryTolerance);
        var search = new PlacedBlockerSearch
        {
            Batch = batch,
            Candidate = candidate,
            CandidateEnvelope = candidateEnvelope,
            Reach = reach,
            Ignored = ignored,
            Blocker = -1,
        };
        placed.Visit(reach, ref search);
        return search.Blocker;
    }

    private struct PlacedBlockerSearch : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal LabelCandidate Candidate;
        internal XyBox CandidateEnvelope;
        internal XyBox Reach;
        internal int Ignored;
        internal int Blocker;

        public bool Visit(int id, XyBox occupiedEnvelope)
        {
            if (id == Ignored)
            {
                return true;
            }

            LabelCandidate occupied = Batch.Placements[id] ?? Batch.Defaults[id];
            if (!occupiedEnvelope.Intersects(Reach))
            {
                return true;
            }

            Batch.PlacedConflictChecks++;
            if (!LabelGeometry.Conflicts(Candidate, occupied, CandidateEnvelope, occupiedEnvelope))
            {
                return true;
            }

            Blocker = id;
            return false;
        }
    }

    private static LabelLayoutResult BuildResult(Batch batch)
    {
        var placedKeys = new List<string>();
        var placedChosen = new List<LabelCandidate?>();
        var unresolvedKeys = new List<string>();
        var unresolvedChosen = new List<LabelCandidate?>();
        int byObstacle = 0, byPlaced = 0;
        int unresolved = 0;
        for (int i = 0; i < batch.Placements.Length; i++)
        {
            string key = batch.Defaults[i].TextKey;
            if (batch.Placements[i] is { } candidate)
            {
                placedKeys.Add(key);
                placedChosen.Add(candidate);
                continue;
            }

            unresolved++;
            unresolvedKeys.Add(key);
            unresolvedChosen.Add(null);
            byObstacle += batch.Traces[i].ByObstacle;
            byPlaced += batch.Traces[i].ByPlaced;
        }

        var components = new List<LabelComponentPlan>(2);
        if (placedKeys.Count > 0)
        {
            components.Add(new LabelComponentPlan(placedKeys, placedChosen));
        }

        if (unresolvedKeys.Count > 0)
        {
            LabelRejectReason reason = byPlaced > byObstacle ? LabelRejectReason.TextBlocked
                : byObstacle > 0 ? LabelRejectReason.ObstacleBlocked
                : LabelRejectReason.NoCandidate;
            components.Add(new LabelComponentPlan(unresolvedKeys, unresolvedChosen, reason));
        }

        int candidateCount = Enumerable.Range(0, batch.Created.Length)
            .Sum(i => Math.Max(batch.Created[i]?.Count ?? 0, batch.CandidateCounts[i]));

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.ObstacleHits, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount, batch.Traces);
    }
}
