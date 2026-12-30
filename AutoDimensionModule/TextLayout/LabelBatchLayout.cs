using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

internal static partial class LabelBatchLayout
{
    private readonly record struct StackColumn(LabelCandidate Locked, int MaxRow, int LockedIndex);

    // net48: в BCL нет ReferenceEqualityComparer.
    private sealed class SameCandidate : IEqualityComparer<LabelCandidate>
    {
        internal static readonly SameCandidate Instance = new();

        public bool Equals(LabelCandidate? left, LabelCandidate? right) => ReferenceEquals(left, right);

        public int GetHashCode(LabelCandidate candidate) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(candidate);
    }

    private sealed class SameCandidateObstacles : IEqualityComparer<(LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles)>
    {
        internal static readonly SameCandidateObstacles Instance = new();

        public bool Equals((LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles) left, (LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles) right)
            => ReferenceEquals(left.Candidate, right.Candidate) && ReferenceEquals(left.Obstacles, right.Obstacles);

        public int GetHashCode((LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles) item)
            => unchecked((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item.Candidate) * 397)
                ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item.Obstacles));
    }

    // Снимок свободных кандидатов подписи: при сдвиге одной подписи перепроверяются только кандидаты рядом.
    private sealed class FreeCountState
    {
        internal LabelCandidate[] Candidates = [];
        internal bool[] Eligible = [];
        internal bool[] Free = [];
        internal bool[] IsColumn = [];
        // Огибающая с допуском нужна только для отбора кандидатов рядом с изменившейся позицией.
        internal XyBox[] Reaches = [];
        internal int Count;
        internal int StandaloneCount;
    }

    internal sealed class CandidateCache
    {
        private const int MaxCandidates = 1000000;
        private readonly Dictionary<(LayoutLabel Label, LabelRole Role), (LabelCandidate[] Candidates, int Count)> _entries = [];
        private readonly Dictionary<(LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles), (bool Clear, int Hits)> _obstacleClear = new(SameCandidateObstacles.Instance);
        private int _count;

        internal int Misses { get; private set; }

        internal LabelCandidate[] Get(LayoutLabel label, LabelRole role, Dictionary<LabelSlotKey, LabelCandidate> created, out int count)
        {
            var key = (label, role);
            if (_entries.TryGetValue(key, out var cached))
            {
                count = cached.Count;
                return cached.Candidates;
            }

            Misses++;
            LabelCandidate[] candidates = [.. LabelCandidates.EnumerateCandidates(label, role, created)];
            count = created.Count;
            if (_count + candidates.Length <= MaxCandidates)
            {
                _entries.Add(key, (candidates, count));
                _count += candidates.Length;
            }
            return candidates;
        }

        internal bool TryGetObstacleClear(LabelCandidate candidate, IReadOnlyList<LabelQuad> obstacles, out bool clear, out int hits)
        {
            if (_obstacleClear.TryGetValue((candidate, obstacles), out var cached))
            {
                clear = cached.Clear;
                hits = cached.Hits;
                return true;
            }

            clear = false;
            hits = 0;
            return false;
        }

        internal void SetObstacleClear(LabelCandidate candidate, IReadOnlyList<LabelQuad> obstacles, bool clear, int hits)
        {
            if (_obstacleClear.Count < MaxCandidates)
            {
                _obstacleClear[(candidate, obstacles)] = (clear, hits);
            }
        }
    }

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, LabelRole[] roles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> indexes, CandidateCache? cache, IReadOnlyList<ChainDimensionLine>? chainLines = null)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly (IReadOnlyList<ChainDimensionLine> Lines, PlanXyIndex Index)? DimensionLines = chainLines is { Count: > 0 }
            ? (chainLines, new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(labels[0].Height))) : null;
        internal readonly ILookup<int, int> Chains = Enumerable.Range(0, labels.Count).ToLookup(i => labels[i].ChainId);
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
        // Подписи, вставшие столбиком/ёлочкой на размещённый текст: опора защищена от ремонта.
        internal readonly Dictionary<int, List<int>> StackAnchors = [];
        internal readonly HashSet<int> ChainEdges = [];
        // Adjacent short labels outside one stack group (TrySwapNeighbor).
        internal readonly Dictionary<int, List<int>> ShortNeighbors = [];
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
        internal readonly (double Min, double Max)[] AdjacentAlongBounds = [.. Enumerable.Repeat((double.NegativeInfinity, double.PositiveInfinity), labels.Count)];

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

    internal static LabelLayoutResult ArrangeLabels(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles,
        Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex>? indexes = null,
        bool reuseFreeCounts = true,
        int abortUnresolved = int.MaxValue,
        CandidateCache? cache = null,
        IReadOnlyList<ChainDimensionLine>? chainLines = null)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
        var batch = new Batch(labels, obstacles, roles, indexes ?? [], cache, chainLines);
        PrepareBatch(batch);
        bool truncated = ArrangeBatch(batch, reuseFreeCounts, abortUnresolved);
        return truncated
            ? new LabelLayoutResult([], batch.PermanentUnresolved) { Truncated = true }
            : BuildResult(batch);
    }

    private static void PrepareBatch(Batch batch)
    {
        foreach (var chain in batch.Chains)
        {
            // Sequence grows along Label.Along (guaranteed by callers via OrderByAlong).
            int[] sequence = [.. chain.OrderBy(i => batch.Labels[i].Sequence)];
            if (sequence.Length < 2)
            {
                continue;
            }

            for (int k = 0; k < sequence.Length; k++)
            {
                int idx = sequence[k];
                LayoutLabel current = batch.Labels[idx];
                double curCenter = current.Origin.Dot(current.Along);
                double curHalf = current.Length * 0.5;
                double minAlong = k == 0
                    ? double.NegativeInfinity
                    : Math.Min(curCenter - curHalf, GetSegmentStart(batch.Labels[sequence[k - 1]], current.Along));
                double maxAlong = k == sequence.Length - 1
                    ? double.PositiveInfinity
                    : Math.Max(curCenter + curHalf, GetSegmentEnd(batch.Labels[sequence[k + 1]], current.Along));
                batch.AdjacentAlongBounds[idx] = (minAlong, maxAlong);
            }

            for (int k = 1; k < sequence.Length; k++)
            {
                int left = sequence[k - 1], right = sequence[k];
                int group = batch.Roles[left].StackGroupId;
                if (!LabelClassifier.FitsOnSegment(batch.Labels[left]) && !LabelClassifier.FitsOnSegment(batch.Labels[right])
                    && (group == 0 || group != batch.Roles[right].StackGroupId))
                {
                    AddShortNeighbor(batch, left, right);
                    AddShortNeighbor(batch, right, left);
                }
            }

            batch.ChainEdges.Add(sequence[0]);
            batch.ChainEdges.Add(sequence[^1]);
        }

        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.CreateDefaultCandidate(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<LabelSlotKey, LabelCandidate> { { LabelSlotKey.Of(staff), staff } };
            batch.Traces[i].Role = batch.Roles[i];
        }

        BuildObstacleIndexes(batch);
        if (batch.DimensionLines is (var lines, var index))
        {
            for (int i = 0; i < lines.Count; i++)
            {
                index.Add(i, lines[i].Frame.Bounds);
            }
        }
    }

    private static void AddShortNeighbor(Batch batch, int label, int neighbor)
    {
        if (!batch.ShortNeighbors.TryGetValue(label, out List<int>? neighbors))
        {
            batch.ShortNeighbors[label] = neighbors = [];
        }

        neighbors.Add(neighbor);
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

            PlanXyIndex index = PlanXyIndex.FromQuads(boxes, LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[i].Height));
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
        bool clear;
        if (batch.Cache is { } cache && cache.TryGetObstacleClear(candidate, boxes, out bool cachedClear, out int cachedHits))
        {
            batch.ObstacleHits += cachedHits;
            clear = cachedClear;
        }
        else
        {
            var search = new ObstacleClearSearch { Batch = batch, Boxes = boxes, Frame = candidate.Frame, Clear = true };
            batch.Indexes[boxes].Visit(candidate.Box, ref search);
            clear = search.Clear;
            batch.Cache?.SetObstacleClear(candidate, boxes, search.Clear, search.Clear ? 0 : 1);
        }

        if (clear && !IsDimensionLineClear(batch, labelIndex, candidate, out _))
        {
            clear = false;
        }

        batch.ObstacleClear[candidate] = clear;
        return clear;
    }

    private static bool IsDimensionLineClear(Batch batch, int labelIndex, LabelCandidate candidate, out int blockingChainId)
    {
        blockingChainId = -1;
        if (batch.DimensionLines is not (var lines, var index))
        {
            return true;
        }

        int? ignoredChain = candidate.Row == 0 && candidate.Side > 0 ? batch.Labels[labelIndex].ChainId : null;
        var search = new DimensionLineSearch(lines, candidate.Frame, ignoredChain);
        index.Visit(candidate.Box, ref search);
        bool blocked = search.FirstHit < lines.Count;
        blockingChainId = blocked ? lines[search.FirstHit].ChainId : -1;
        return !blocked;
    }

    private struct DimensionLineSearch(IReadOnlyList<ChainDimensionLine> lines, LabelQuad frame, int? ignoredChain) : PlanXyIndex.IVisitor
    {
        internal int FirstHit = lines.Count;

        public bool Visit(int id, XyBox box)
        {
            // The first input line must win regardless of the order of grid cells.
            if (id < FirstHit && lines[id].ChainId != ignoredChain && frame.Intersects(lines[id].Frame))
            {
                FirstHit = id;
            }

            return FirstHit != 0;
        }
    }

    private static bool IsBlockedOnlyByDimensionLines(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        if (IsDimensionLineClear(batch, i, candidate, out _) || !HasNeighborGap(batch, i, candidate) || FindPlacedBlocker(batch, candidate, placed) >= 0)
        {
            return false;
        }

        var boxes = batch.Obstacles[i];
        var search = new ObstacleClearSearch { Batch = batch, Boxes = boxes, Frame = candidate.Frame, Clear = true };
        batch.Indexes[boxes].Visit(candidate.Box, ref search);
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

    private sealed class ArrangementContext
    {
        internal required int[] Order { get; init; }
        internal required bool[] Done { get; init; }
        internal required bool[] Competing { get; init; }
        internal required PlanXyIndex Placed { get; init; }
        internal required PlanXyIndex FreeCountIndex { get; init; }
        internal required int[] FreeCounts { get; init; }
        internal required LabelCandidate?[] Previous { get; init; }
        internal required List<int>[] Dependents { get; init; }
        internal required ILookup<int, int> StackGroups { get; init; }
        internal required int[] Visited { get; init; }
        internal int VisitStamp;
        internal bool ReuseFreeCounts;
    }

    private static bool ArrangeBatch(Batch batch, bool reuseFreeCounts, int abortUnresolved)
    {
        int[] order = SortLabelsForPlacement(batch);
        double cellSize = LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height);
        var ctx = new ArrangementContext
        {
            Order = order,
            Done = new bool[order.Length],
            Competing = FindCompetingLabels(batch),
            Placed = new PlanXyIndex(cellSize),
            FreeCountIndex = new PlanXyIndex(cellSize),
            FreeCounts = [.. Enumerable.Repeat(-1, order.Length)],
            Previous = new LabelCandidate?[order.Length],
            Dependents = FindFreeCountDependents(batch),
            StackGroups = Enumerable.Range(0, batch.Labels.Count)
                .Where(i => batch.Roles[i].StackGroupId != 0).ToLookup(i => batch.Roles[i].StackGroupId),
            Visited = new int[order.Length],
            ReuseFreeCounts = reuseFreeCounts,
        };

        while (batch.Processed < order.Length)
        {
            int first = SelectNextLabelToPlace(batch, ctx);

            PlaceNextLabel(batch, first, ctx.Placed, ctx.Done);
            if (abortUnresolved != int.MaxValue)
            {
                CountPermanent(batch, first, ctx.Done);
                int partner = batch.Roles[first].GroupPartnerIndex;
                if (partner >= 0)
                {
                    CountPermanent(batch, partner, ctx.Done);
                }

                // U — первый критерий PlanKey; окончательно неразмещаемых уже не станет меньше, чем у лучшего плана.
                if (batch.PermanentUnresolved > abortUnresolved)
                {
                    return true;
                }
            }

            ctx.FreeCountIndex.Remove(first);
            UpdateFreeCountsAfterPlacement(batch, first, ctx);
        }

        return false;
    }

    private static int[] SortLabelsForPlacement(Batch batch)
    {
        int[] order = [.. Enumerable.Range(0, batch.Labels.Count)];
        Array.Sort(order, (left, right) =>
        {
            LabelRole l = batch.Roles[left], r = batch.Roles[right];
            int kind = ((int)l.Kind).CompareTo((int)r.Kind);
            if (kind != 0)
            {
                return kind;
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

            bool leftBack = l.AlongPreference == AlongDirection.Negative;
            bool rightBack = r.AlongPreference == AlongDirection.Negative;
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

        return order;
    }

    private static int SelectNextLabelToPlace(Batch batch, ArrangementContext ctx)
    {
        int? firstOfKind = null;
        var eligible = new List<int>();
        HashSet<int>? chainsWithPositive = null;
        foreach (int i in ctx.Order)
        {
            if (ctx.Done[i])
            {
                continue;
            }

            // The order is sorted by kind, so only the first unfinished kind can place next.
            firstOfKind ??= i;
            if (batch.Roles[i].Kind != batch.Roles[firstOfKind.Value].Kind)
            {
                break;
            }

            if (!AnchorsReady(batch, i, ctx.Done))
            {
                continue;
            }

            if (!ctx.Competing[i])
            {
                return i;
            }

            if (!ctx.ReuseFreeCounts || ctx.FreeCounts[i] < 0)
            {
                CountFreeCandidates(batch, i, ctx.Placed, ctx.FreeCountIndex, ctx.FreeCounts);
            }

            eligible.Add(i);
            if (ctx.FreeCounts[i] > 0)
            {
                (chainsWithPositive ??= []).Add(batch.Labels[i].ChainId);
            }
        }

        int best = SelectBestEligibleLabel(batch, ctx, eligible, chainsWithPositive);
        return best >= 0 ? best : firstOfKind ?? -1;
    }

    private static int SelectBestEligibleLabel(
        Batch batch,
        ArrangementContext ctx,
        List<int> eligible,
        HashSet<int>? chainsWithPositive)
    {
        int best = -1, fewest = int.MaxValue;
        double nearestColumnShift = double.PositiveInfinity;
        bool hasAnyStandaloneSelected = false;
        foreach (int i in eligible)
        {
            int count = ctx.FreeCounts[i];
            if (count == 0 && chainsWithPositive is not null && chainsWithPositive.Contains(batch.Labels[i].ChainId))
            {
                continue;
            }

            bool hasStandalone = (batch.FreeStates[i]?.StandaloneCount ?? 0) > 0;
            // Column-only labels place after standalone ones in this category and nearest-to-anchor first so leaders nest cleanly.
            if (!hasStandalone && count > 0)
            {
                if (fewest == 0 || hasAnyStandaloneSelected)
                {
                    continue;
                }

                double minShift = GetMinFreeColumnShift(batch.FreeStates[i]);
                if (minShift < nearestColumnShift - LabelLayoutConfig.GeometryTolerance
                    || (Math.Abs(minShift - nearestColumnShift) <= LabelLayoutConfig.GeometryTolerance && count < fewest))
                {
                    best = i;
                    fewest = count;
                    nearestColumnShift = minShift;
                }

                continue;
            }

            if (count < fewest || (fewest > 0 && !hasAnyStandaloneSelected && hasStandalone))
            {
                best = i;
                fewest = count;
                hasAnyStandaloneSelected = count > 0 && hasStandalone;
            }
        }

        return best;
    }

    private static double GetMinFreeColumnShift(FreeCountState? state)
    {
        if (state is null)
        {
            return double.PositiveInfinity;
        }

        double minShift = double.PositiveInfinity;
        for (int k = 0; k < state.Candidates.Length; k++)
        {
            if (state.Free[k] && state.IsColumn[k])
            {
                minShift = Math.Min(minShift, Math.Abs(state.Candidates[k].AlongShift));
            }
        }

        return minShift;
    }

    private static void UpdateFreeCountsAfterPlacement(Batch batch, int first, ArrangementContext ctx)
    {
        for (int i = 0; i < ctx.Previous.Length; i++)
        {
            if (ReferenceEquals(ctx.Previous[i], batch.Placements[i]) && i != first)
            {
                continue;
            }

            // Removal can free a candidate just as insertion can block it; unresolved labels occupy their default.
            LabelCandidate oldPlacement = ctx.Previous[i] ?? batch.Defaults[i];
            LabelCandidate newPlacement = batch.Placements[i] ?? batch.Defaults[i];
            if (ctx.ReuseFreeCounts)
            {
                if (++ctx.VisitStamp == int.MaxValue)
                {
                    Array.Clear(ctx.Visited, 0, ctx.Visited.Length);
                    ctx.VisitStamp = 1;
                }

                var update = new FreeCountUpdate
                {
                    Batch = batch,
                    FreeCounts = ctx.FreeCounts,
                    OldPlacement = oldPlacement,
                    NewPlacement = newPlacement,
                    Placed = ctx.Placed,
                    Visited = ctx.Visited,
                    Stamp = ctx.VisitStamp,
                };
                ctx.FreeCountIndex.Visit(oldPlacement.Envelope, ref update);
                ctx.FreeCountIndex.Visit(newPlacement.Envelope, ref update);
            }
            else
            {
                ctx.FreeCountIndex.Visit(oldPlacement.Envelope, neighbor => ctx.FreeCounts[neighbor] = -1);
                ctx.FreeCountIndex.Visit(newPlacement.Envelope, neighbor => ctx.FreeCounts[neighbor] = -1);
            }

            foreach (int dependent in ctx.Dependents[i])
            {
                ctx.FreeCounts[dependent] = -1;
            }

            int group = batch.Roles[i].StackGroupId;
            if (group != 0)
            {
                foreach (int dependent in ctx.StackGroups[group])
                {
                    ctx.FreeCounts[dependent] = -1;
                }
            }

            ctx.Previous[i] = batch.Placements[i];
        }
    }

    private static void CountFreeCandidates(Batch batch, int i, PlanXyIndex placed, PlanXyIndex freeCountIndex, int[] freeCounts)
    {
        if (batch.Candidates[i] is null)
        {
            batch.Candidates[i] = batch.Cache is { } cache
                ? cache.Get(batch.Labels[i], batch.Roles[i], batch.Created[i], out batch.CandidateCounts[i])
                : [.. LabelCandidates.EnumerateCandidates(batch.Labels[i], batch.Roles[i], batch.Created[i])];
        }
        var positionIndices = new Dictionary<LabelPoint, int>();
        var candidates = new List<LabelCandidate>();
        var eligible = new List<bool>();
        var free = new List<bool>();
        var isColumn = new List<bool>();
        var reaches = new List<XyBox>();
        double tolerance = LabelLayoutConfig.GeometryTolerance;
        XyBox? candidateReach = null;
        int freeCount = 0;
        int standaloneCount = 0;
        foreach ((LabelCandidate candidate, bool column) in EnumerateTaggedPlacementCandidates(batch, i))
        {
            if (positionIndices.TryGetValue(candidate.Position, out int existing))
            {
                if (!column && isColumn[existing])
                {
                    isColumn[existing] = false;
                    if (free[existing])
                    {
                        standaloneCount++;
                    }
                }

                continue;
            }

            positionIndices[candidate.Position] = candidates.Count;
            candidateReach = candidateReach?.Union(candidate.Envelope) ?? candidate.Envelope;
            reaches.Add(batch.EnvelopeOf(candidate).Expand(tolerance));
            bool fits = HasNeighborGap(batch, i, candidate) && IsObstacleClear(batch, i, candidate);
            bool isFree = fits && FindPlacedBlocker(batch, candidate, placed) < 0;
            candidates.Add(candidate);
            eligible.Add(fits);
            free.Add(isFree);
            isColumn.Add(column);
            if (isFree)
            {
                freeCount++;
                if (!column)
                {
                    standaloneCount++;
                }
            }
        }

        var state = new FreeCountState
        {
            Candidates = [.. candidates],
            Eligible = [.. eligible],
            Free = [.. free],
            IsColumn = [.. isColumn],
            Reaches = [.. reaches],
            Count = freeCount,
            StandaloneCount = standaloneCount,
        };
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
                : FindPlacedBlocker(batch, candidate, placed) < 0;
            if (free == state.Free[k])
            {
                continue;
            }

            state.Free[k] = free;
            int delta = free ? 1 : -1;
            state.Count += delta;
            if (!state.IsColumn[k])
            {
                state.StandaloneCount += delta;
            }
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
            LabelRole role = batch.Roles[i];
            if (role.NegativeLineNeighborIndex >= 0)
            {
                dependents[role.NegativeLineNeighborIndex].Add(i);
            }
            if (role.PositiveLineNeighborIndex >= 0)
            {
                dependents[role.PositiveLineNeighborIndex].Add(i);
            }
            if (role.GroupPartnerIndex >= 0)
            {
                dependents[role.GroupPartnerIndex].Add(i);
                dependents[i].Add(role.GroupPartnerIndex);
            }
        }

        foreach (var chain in batch.Chains)
        {
            int[] items = [.. chain];
            for (int a = 0; a < items.Length; a++)
            {
                int ia = items[a];
                for (int b = a + 1; b < items.Length; b++)
                {
                    int ib = items[b];
                    double maxWidth = Math.Max(batch.Labels[ia].Width, batch.Labels[ib].Width);
                    double maxPitch = Math.Max(batch.Labels[ia].AlongPitch, batch.Labels[ib].AlongPitch);
                    double maxHeight = Math.Max(batch.Labels[ia].Height, batch.Labels[ib].Height);
                    double reach = LabelLayoutConfig.StackMaxAlongDistance(maxHeight)
                        + LabelLayoutConfig.CalculateAlongOffset(LabelLayoutConfig.FitMaxAlongSteps, maxWidth, maxPitch)
                        + LabelLayoutConfig.CalculateAlongOffset(LabelLayoutConfig.ChainEndMaxAlongSteps, maxWidth, maxPitch)
                        + (maxHeight * 2);
                    if ((batch.Labels[ia].DefaultPosition - batch.Labels[ib].DefaultPosition).Length <= reach + LabelLayoutConfig.GeometryTolerance)
                    {
                        dependents[ia].Add(ib);
                        dependents[ib].Add(ia);
                    }
                }
            }
        }

        return dependents;
    }

    private static bool[] FindCompetingLabels(Batch batch)
    {
        var competing = new bool[batch.Labels.Count];
        var index = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height));
        var singles = new List<(int Label, XyBox Reach)>();
        foreach (var chain in batch.Chains)
        {
            int first = chain.First();
            bool multiple = chain.Count() > 1;
            XyBox reach = batch.Defaults[first].Envelope;
            double margin = 0;
            foreach (int i in chain)
            {
                LayoutLabel label = batch.Labels[i];
                reach = reach.Union(batch.Defaults[i].Envelope).Union(XyBox.Around(label.Origin.X, label.Origin.Y, 0));
                double along = LabelLayoutConfig.CalculateAlongOffset(LabelLayoutConfig.FitMaxAlongSteps, label.Width, label.AlongPitch)
                    + (LabelLayoutConfig.MaxRows * label.AlongPitch);
                double row = LabelLayoutConfig.CalculateRowOffset(LabelLayoutConfig.MaxRows, label.Height, label.RowPitch);
                margin = Math.Max(margin, along + row + label.Height);
                competing[i] = multiple;
            }

            // Labels on the same chain share one reach and already compete with each other.
            reach = reach.Expand(margin);
            index.Add(first, reach);
            if (!multiple)
            {
                singles.Add((first, reach));
            }
        }

        foreach ((int label, XyBox reach) in singles)
        {
            competing[label] = !index.Visit(reach, other => other == label);
        }

        return competing;
    }

    private static bool AnchorsReady(Batch batch, int i, bool[] done)
    {
        LabelRole role = batch.Roles[i];
        if ((role.NegativeLineNeighborIndex >= 0 && !done[role.NegativeLineNeighborIndex])
            || (role.PositiveLineNeighborIndex >= 0 && !done[role.PositiveLineNeighborIndex]))
        {
            return false;
        }

        int partner = role.GroupPartnerIndex;
        return partner < 0 || done[partner] || batch.ChainEdges.Contains(i)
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
        bool alreadyIndexed = PlaceLabel(batch, i, placed);
        if (alreadyIndexed)
        {
            return;
        }

        bool fits = batch.Roles[i].IsFit;
        bool repaired = batch.Placements[i] is null && TryRepairPlacement(batch, i, placed);
        if (batch.Placements[i] is null && fits)
        {
            batch.Placements[i] = batch.Defaults[i];
            batch.Traces[i].FitFallback = true;
        }

        batch.Traces[i].LineFirst = fits
            ? (batch.Placements[i] is not { Row: 0, IsNeighborLine: false } || batch.Traces[i].FitFallback)
                && batch.Traces[i].BlockingLineChains is { Count: > 0 }
            : repaired;

        int partner = batch.Roles[i].GroupPartnerIndex;
        bool partnerDone = partner >= 0 && done[partner];
        if (batch.Placements[i] is { } chosen)
        {
            placed.Add(i, chosen.Envelope);
            RecordColumnPlacement(batch, i, chosen);
            if (partnerDone && batch.Placements[partner] is null)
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
            foreach (LabelCandidate candidate in LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row))
            {
                if (Math.Abs(candidate.AlongShift) > LabelLayoutConfig.GeometryTolerance
                    && TryAcceptCandidate(batch, i, candidate, placed))
                {
                    placed.Add(i, candidate.Envelope);
                    return true;
                }
            }
        }

        return false;
    }

    private readonly record struct LowerRowAnchor(int Index, LabelCandidate Anchor, double Shift, double DefaultDist, double ProbeDist, int MaxRow);

    private readonly record struct DeferredLowerRowAnchor(int ProbeRow, int ProbeSide, LowerRowAnchor Match);

    private sealed class ColumnProbeState(Batch batch, int labelIndex, int climbRow)
    {
        private readonly Batch _batch = batch;
        private readonly int _labelIndex = labelIndex;
        private readonly int _climbRow = climbRow;
        private readonly Dictionary<(int Index, int Side), int> _maxTriedRow = [];
        private readonly List<DeferredLowerRowAnchor> _deferred = [];
        private int _prevRow;
        private int _prevSide;

        internal bool ShouldFlush(LabelCandidate candidate)
        {
            if (_prevRow == 0)
            {
                return false;
            }

            // Flush Row 1 deferred non-overlapping anchors only after both Side +1 and Side -1 of Row 1 are tried.
            return _prevRow == 1 ? candidate.Row != 1 : candidate.Row != _prevRow || candidate.Side != _prevSide;
        }

        internal void TrackCandidate(LabelCandidate candidate)
        {
            _prevRow = candidate.Row;
            _prevSide = candidate.Side;
        }

        internal List<LowerRowAnchor> FindPriorityAnchors(LabelCandidate probe)
        {
            LayoutLabel label = _batch.Labels[_labelIndex];
            int chainId = label.ChainId;
            double maxDist = LabelLayoutConfig.StackMaxAlongDistance(label.Height) + LabelLayoutConfig.GeometryTolerance;
            var matches = new List<LowerRowAnchor>();
            for (int j = 0; j < _batch.Labels.Count; j++)
            {
                if (j == _labelIndex || _batch.Labels[j].ChainId != chainId)
                {
                    continue;
                }

                if (_batch.Placements[j] is not { } anchor || anchor.Row >= probe.Row)
                {
                    continue;
                }

                if (anchor.Row == 0 && Math.Abs(anchor.AlongShift) <= LabelLayoutConfig.GeometryTolerance)
                {
                    continue;
                }

                if (anchor.Row > 0 && anchor.Side != probe.Side)
                {
                    continue;
                }

                double probeDist = Math.Abs((anchor.Position - probe.Position).Dot(label.Along));
                if (probeDist > maxDist)
                {
                    continue;
                }

                double shift = (anchor.Position - label.DefaultPosition).Dot(label.Along);
                if (anchor.Row == 0 && Math.Abs(shift) <= LabelLayoutConfig.GeometryTolerance)
                {
                    continue;
                }

                bool overlapsProbe = probeDist < (label.Width * 0.5) + anchor.Frame.HalfWidth - LabelLayoutConfig.GeometryTolerance;
                bool closerThanProbe = Math.Abs(shift) <= Math.Abs(probe.AlongShift) + LabelLayoutConfig.GeometryTolerance;
                bool overlapsAdjacentStep1 = probe.Step == 1 && overlapsProbe && anchor.Row == probe.Row - 1;
                bool isPriority = closerThanProbe || overlapsAdjacentStep1;
                int maxRow = overlapsAdjacentStep1 ? Math.Max(probe.Row, _climbRow) : probe.Row;
                if (_maxTriedRow.TryGetValue((j, probe.Side), out int triedRow) && triedRow >= maxRow)
                {
                    continue;
                }

                var match = new LowerRowAnchor(j, anchor, shift, Math.Abs(shift), probeDist, maxRow);
                if (isPriority)
                {
                    matches.Add(match);
                }
                else
                {
                    _deferred.Add(new DeferredLowerRowAnchor(probe.Row, probe.Side, match));
                }
            }

            matches.Sort(CompareLowerRowAnchors);
            return matches;
        }

        internal DeferredLowerRowAnchor[] DrainDeferredAnchors()
        {
            if (_deferred.Count == 0)
            {
                return [];
            }

            _deferred.Sort(static (left, right) =>
            {
                int side = right.ProbeSide.CompareTo(left.ProbeSide);
                if (side != 0)
                {
                    return side;
                }

                int anchor = CompareLowerRowAnchors(left.Match, right.Match);
                return anchor != 0 ? anchor : left.ProbeRow.CompareTo(right.ProbeRow);
            });
            DeferredLowerRowAnchor[] drained = [.. _deferred];
            _deferred.Clear();
            return drained;
        }

        internal (LabelCandidate TargetAnchor, int StartRow)? PrepareTarget(int probeRow, int probeSide, LowerRowAnchor match)
        {
            if (_maxTriedRow.TryGetValue((match.Index, probeSide), out int prevMaxRow) && prevMaxRow >= match.MaxRow)
            {
                return null;
            }

            int startRow = Math.Max(probeRow, match.Anchor.Row + 1);
            if (prevMaxRow > 0)
            {
                startRow = Math.Max(startRow, prevMaxRow + 1);
            }

            _maxTriedRow[(match.Index, probeSide)] = Math.Max(prevMaxRow, match.MaxRow);
            int targetSide = match.Anchor.Row == 0 ? probeSide : match.Anchor.Side;
            LabelCandidate targetAnchor = match.Anchor with { Side = targetSide, AlongShift = match.Shift };
            return (targetAnchor, startRow);
        }
    }

    private static bool PlaceLabel(Batch batch, int i, PlanXyIndex placed)
    {
        LayoutLabel label = batch.Labels[i];
        bool isFit = batch.Roles[i].IsFit;
        bool raisedStarted = false;
        bool swapTried = false;
        // First placement: rows 4-5 wait for their own probe, so a closer slot on the other side gets its turn.
        var probeState = new ColumnProbeState(batch, i, LabelLayoutConfig.TwoSidedRows);
        IEnumerable<LabelCandidate> own = batch.Candidates[i] ?? LabelCandidates.EnumerateCandidates(label, batch.Roles[i], batch.Created[i]);

        foreach (LabelCandidate candidate in own)
        {
            if (probeState.ShouldFlush(candidate) && FlushDeferredAnchors(batch, i, placed, probeState))
            {
                return false;
            }

            if (candidate.Row != 0)
            {
                if (!raisedStarted)
                {
                    raisedStarted = true;
                    if (TryTransitionToRaised(batch, i, placed, isFit))
                    {
                        return false;
                    }
                }

                if (!swapTried && candidate.Side < 0)
                {
                    swapTried = true;
                    if (TrySwapColumn(batch, i, placed) || TrySwapNeighbor(batch, i, placed))
                    {
                        return true;
                    }
                }

                if (TryPlacePriorityAnchors(batch, i, placed, probeState, candidate))
                {
                    return false;
                }
            }

            probeState.TrackCandidate(candidate);

            if (IsWithinAdjacentSegments(batch, i, candidate) && TryAcceptCandidate(batch, i, candidate, placed))
            {
                batch.Placements[i] = TightenSegmentEnd(batch, i, candidate, placed);
                return false;
            }
        }

        if (FlushDeferredAnchors(batch, i, placed, probeState))
        {
            return false;
        }

        if (!raisedStarted && TryTransitionToRaised(batch, i, placed, isFit))
        {
            return false;
        }

        return !swapTried && (TrySwapColumn(batch, i, placed) || TrySwapNeighbor(batch, i, placed));
    }

    private static bool FlushDeferredAnchors(Batch batch, int i, PlanXyIndex placed, ColumnProbeState state)
    {
        foreach (DeferredLowerRowAnchor item in state.DrainDeferredAnchors())
        {
            if (TryPlaceAnchorColumn(batch, i, placed, state, item))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryPlacePriorityAnchors(Batch batch, int i, PlanXyIndex placed, ColumnProbeState state, LabelCandidate probe)
    {
        foreach (LowerRowAnchor match in state.FindPriorityAnchors(probe))
        {
            var item = new DeferredLowerRowAnchor(probe.Row, probe.Side, match);
            if (TryPlaceAnchorColumn(batch, i, placed, state, item))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryTransitionToRaised(Batch batch, int i, PlanXyIndex placed, bool isFit)
    {
        if (!isFit)
        {
            return false;
        }

        if (batch.Traces[i].Probes > 0 && TryRepairPlacement(batch, i, placed, lineOnly: true))
        {
            return true;
        }

        if (IsBlockedOnlyByDimensionLines(batch, i, batch.Defaults[i], placed))
        {
            batch.Placements[i] = batch.Defaults[i];
            batch.Traces[i].FitFallback = true;
            return true;
        }

        return false;
    }

    // A segment-end slide takes all the room; pull it back to the smallest shift that is still clear.
    private static LabelCandidate TightenSegmentEnd(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        LayoutLabel label = batch.Labels[i];
        if (!batch.Roles[i].IsFit || candidate.Row != 0 || candidate.IsNeighborLine || candidate.Step != 1
            || Math.Abs(candidate.AlongShift) >= LabelLayoutConfig.CalculateAlongOffset(1, label.Width, label.AlongPitch) - LabelLayoutConfig.GeometryTolerance)
        {
            return candidate;
        }

        // shortcut: bisection assumes one blocked stretch next to the default slot; a gap in the middle is not found.
        double sign = Math.Sign(candidate.AlongShift), low = 0, high = Math.Abs(candidate.AlongShift);
        LabelCandidate best = candidate;
        while (high - low > LabelLayoutConfig.SegmentEndSlidePrecisionHeightFactor * label.Height)
        {
            double mid = (low + high) / 2;
            LabelCandidate probe = LabelCandidates.RebaseCandidate(label, candidate, label.DefaultPosition + (label.Along * (sign * mid)));
            if (HasNeighborGap(batch, i, probe) && IsCandidateFree(batch, i, probe, placed))
            {
                high = mid;
                best = probe;
            }
            else
            {
                low = mid;
            }
        }

        return best;
    }

    private static int CompareLowerRowAnchors(LowerRowAnchor left, LowerRowAnchor right)
    {
        int defaultDist = left.DefaultDist.CompareTo(right.DefaultDist);
        if (defaultDist != 0)
        {
            return defaultDist;
        }

        int probeDist = left.ProbeDist.CompareTo(right.ProbeDist);
        if (probeDist != 0)
        {
            return probeDist;
        }

        int row = left.Anchor.Row.CompareTo(right.Anchor.Row);
        return row != 0 ? row : left.Index.CompareTo(right.Index);
    }

    private static bool TryPlaceAnchorColumn(Batch batch, int i, PlanXyIndex placed, ColumnProbeState state, DeferredLowerRowAnchor item)
    {
        int anchorIndex = item.Match.Index;
        bool TryAccept(LabelCandidate candidate)
        {
            if (!TryAcceptCandidate(batch, i, candidate, placed))
            {
                return false;
            }

            RecordStackAnchor(batch, anchorIndex, i);
            return true;
        }

        bool columnsAbandoned = false;
        int currentRow = -1;
        bool anyOwnBlocked = false;
        foreach ((LabelCandidate candidate, bool isColumn, int row) in EnumerateTaggedAnchorStackCandidates(batch.Labels[i], state, item))
        {
            if (isColumn)
            {
                if (columnsAbandoned)
                {
                    continue;
                }

                if (TryAccept(candidate))
                {
                    return true;
                }

                // A column slot free of own-chain text ends the column phase; rows fall through to herringbone.
                columnsAbandoned = !IsBlockedByOwnChainText(batch, i, candidate, placed);
                continue;
            }

            // A herringbone row where nothing was blocked by own chain text ends the search.
            if (row != currentRow)
            {
                if (currentRow >= 0 && !anyOwnBlocked)
                {
                    return false;
                }

                currentRow = row;
                anyOwnBlocked = false;
            }

            if (TryAccept(candidate))
            {
                return true;
            }

            anyOwnBlocked |= IsBlockedByOwnChainText(batch, i, candidate, placed);
        }

        return false;
    }

    private static void RecordStackAnchor(Batch batch, int anchorIndex, int followerIndex)
    {
        if (!batch.StackAnchors.TryGetValue(anchorIndex, out List<int>? followers))
        {
            batch.StackAnchors[anchorIndex] = followers = [];
        }

        followers.Add(followerIndex);
    }

    // Column candidates first, then herringbone ones; the tags keep the placement loop's per-phase early exits.
    private static IEnumerable<(LabelCandidate Candidate, bool IsColumn, int Row)> EnumerateTaggedAnchorStackCandidates(LayoutLabel label, ColumnProbeState state, DeferredLowerRowAnchor item)
    {
        if (state.PrepareTarget(item.ProbeRow, item.ProbeSide, item.Match) is not { } target)
        {
            yield break;
        }

        double shift = item.Match.Shift;
        if (Math.Abs(shift) > LabelLayoutConfig.GeometryTolerance)
        {
            for (int row = target.StartRow; row <= item.Match.MaxRow; row++)
            {
                yield return (LabelCandidates.CreateColumnCandidate(label, target.TargetAnchor, row, shift), true, row);
            }
        }

        for (int row = target.StartRow; row <= item.Match.MaxRow; row++)
        {
            foreach (LabelCandidate hb in LabelCandidates.EnumerateHerringboneCandidates(label, target.TargetAnchor, row, shift).Skip(1))
            {
                if (Math.Abs(hb.AlongShift) > LabelLayoutConfig.GeometryTolerance)
                {
                    yield return (hb, false, row);
                }
            }
        }
    }

    private static IEnumerable<LabelCandidate> EnumerateAnchorStackCandidates(LayoutLabel label, ColumnProbeState state, DeferredLowerRowAnchor item)
        => EnumerateTaggedAnchorStackCandidates(label, state, item).Select(static tagged => tagged.Candidate);

    private static bool IsBlockedByOwnChainText(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        if (!IsObstacleClear(batch, i, candidate))
        {
            return false;
        }

        XyBox candidateEnvelope = batch.EnvelopeOf(candidate);
        XyBox reach = candidateEnvelope.Expand(LabelLayoutConfig.GeometryTolerance);
        var checker = new OwnChainBlockerCheck
        {
            Batch = batch,
            Candidate = candidate,
            CandidateEnvelope = candidateEnvelope,
            Reach = reach,
            OwnChainId = batch.Labels[i].ChainId,
            HasOwnBlocker = false,
            HasForeignBlocker = false,
        };
        placed.Visit(reach, ref checker);
        return checker.HasOwnBlocker && !checker.HasForeignBlocker;
    }

    private static IEnumerable<LabelCandidate> EnumeratePlacementCandidates(Batch batch, int i) =>
        EnumerateTaggedPlacementCandidates(batch, i, cache: false).Select(static item => item.Candidate);

    private static IEnumerable<(LabelCandidate Candidate, bool IsColumn)> EnumerateTaggedPlacementCandidates(Batch batch, int i, bool cache = true)
    {
        LayoutLabel label = batch.Labels[i];
        IEnumerable<LabelCandidate> own = batch.Candidates[i] ?? LabelCandidates.EnumerateCandidates(label, batch.Roles[i], cache ? batch.Created[i] : null);
        var probeState = new ColumnProbeState(batch, i, LabelLayoutConfig.MaxRows);
        foreach (LabelCandidate candidate in own)
        {
            if (probeState.ShouldFlush(candidate))
            {
                foreach (DeferredLowerRowAnchor item in probeState.DrainDeferredAnchors())
                {
                    foreach (LabelCandidate stacked in EnumerateAnchorStackCandidates(label, probeState, item))
                    {
                        yield return (stacked, true);
                    }
                }
            }

            if (candidate.Row != 0)
            {
                foreach (LowerRowAnchor match in probeState.FindPriorityAnchors(candidate))
                {
                    var item = new DeferredLowerRowAnchor(candidate.Row, candidate.Side, match);
                    foreach (LabelCandidate stacked in EnumerateAnchorStackCandidates(label, probeState, item))
                    {
                        yield return (stacked, true);
                    }
                }
            }

            probeState.TrackCandidate(candidate);

            if (IsWithinAdjacentSegments(batch, i, candidate))
            {
                yield return (candidate, false);
            }
        }

        foreach (DeferredLowerRowAnchor item in probeState.DrainDeferredAnchors())
        {
            foreach (LabelCandidate stacked in EnumerateAnchorStackCandidates(label, probeState, item))
            {
                yield return (stacked, true);
            }
        }
    }

    private static double GetSegmentStart(LayoutLabel label, LabelPoint along) => label.Origin.Dot(along) - (label.Length * 0.5);

    private static double GetSegmentEnd(LayoutLabel label, LabelPoint along) => label.Origin.Dot(along) + (label.Length * 0.5);

    private static bool IsWithinAdjacentSegments(Batch batch, int i, LabelCandidate candidate)
    {
        if (candidate.Row == 0 && Math.Abs(candidate.AlongShift) <= LabelLayoutConfig.GeometryTolerance)
        {
            return true;
        }

        (double minAlong, double maxAlong) = batch.AdjacentAlongBounds[i];
        double along = candidate.Position.Dot(batch.Labels[i].Along);
        return along >= minAlong - LabelLayoutConfig.GeometryTolerance
            && along <= maxAlong + LabelLayoutConfig.GeometryTolerance;
    }

    private static bool IsCandidateFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        return IsObstacleClear(batch, i, candidate) && FindPlacedBlocker(batch, candidate, placed) < 0;
    }

    private static bool HasNeighborGap(Batch batch, int i, LabelCandidate candidate) =>
        HasNeighborGap(batch.Labels, batch.Roles, batch.Placements, i, candidate);

    internal static bool HasNeighborGap(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelRole> roles, IReadOnlyList<LabelCandidate?> placements, int i, LabelCandidate candidate)
    {
        if (candidate.Row != 0)
        {
            return true;
        }

        double alongShift = Math.Abs(candidate.AlongShift) > LabelLayoutConfig.GeometryTolerance
            ? candidate.AlongShift
            : (candidate.Position - labels[i].DefaultPosition).Dot(labels[i].Along);
        if (Math.Abs(alongShift) <= LabelLayoutConfig.GeometryTolerance)
        {
            return true;
        }

        LabelRole role = roles[i];
        int neighborIndex = alongShift < 0 ? role.NegativeLineNeighborIndex : role.PositiveLineNeighborIndex;
        if (neighborIndex < 0 || placements[neighborIndex] is not { Row: 0 } neighbor)
        {
            return true;
        }

        double direction = alongShift < 0 ? -1 : 1;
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
        double alongSlack = label.AlongPitch + LabelLayoutConfig.GeometryTolerance;
        if (column.Locked.Side == chosen.Side && Math.Abs(column.Locked.AlongShift - chosen.AlongShift) <= alongSlack)
        {
            batch.StackColumns[group] = column with { MaxRow = Math.Max(column.MaxRow, chosen.Row) };
        }
    }

    private static bool TryAcceptCandidate(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        LabelTrace trace = batch.Traces[i];
        LabelRole role = batch.Roles[i];
        bool trackFitBlock = role.IsFit && candidate.Row == 0 && !candidate.IsNeighborLine;
        if (!HasNeighborGap(batch, i, candidate))
        {
            int neighborIndex = candidate.AlongShift < 0 ? role.NegativeLineNeighborIndex : role.PositiveLineNeighborIndex;
            trace.RecordRejection(candidate, neighborIndex);
            return false;
        }

        if (!IsObstacleClear(batch, i, candidate))
        {
            if (trackFitBlock && !IsDimensionLineClear(batch, i, candidate, out int dimChain) && dimChain >= 0)
            {
                (trace.BlockingLineChains ??= []).Add(dimChain);
            }

            trace.RecordRejection(candidate, -1);
            return false;
        }

        int blocker = FindPlacedBlocker(batch, candidate, placed);
        if (blocker >= 0)
        {
            bool otherChain = batch.Labels[blocker].ChainId != batch.Labels[i].ChainId;
            if (trackFitBlock && otherChain)
            {
                (trace.BlockingLineChains ??= []).Add(batch.Labels[blocker].ChainId);
            }

            trace.RecordRejection(candidate, blocker, otherChain);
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

    private struct OwnChainBlockerCheck : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
        internal LabelCandidate Candidate;
        internal XyBox CandidateEnvelope;
        internal XyBox Reach;
        internal int OwnChainId;
        internal bool HasOwnBlocker;
        internal bool HasForeignBlocker;

        public bool Visit(int id, XyBox occupiedEnvelope)
        {
            if (!occupiedEnvelope.Intersects(Reach))
            {
                return true;
            }

            Batch.PlacedConflictChecks++;
            LabelCandidate occupied = Batch.Placements[id] ?? Batch.Defaults[id];
            if (!LabelGeometry.Conflicts(Candidate, occupied, CandidateEnvelope, occupiedEnvelope))
            {
                return true;
            }

            if (Batch.Labels[id].ChainId == OwnChainId)
            {
                HasOwnBlocker = true;
            }
            else
            {
                HasForeignBlocker = true;
                return false;
            }

            return true;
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
