using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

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
        // Огибающая с допуском нужна только для отбора кандидатов рядом с изменившейся позицией.
        internal XyBox[] Reaches = [];
        internal int Count;
    }

    internal sealed class CandidateCache
    {
        private const int MaxCandidates = 1000000;
        private readonly Dictionary<(LayoutLabel Label, LabelRole Role), (LabelCandidate[] Candidates, int Count)> _entries = [];
        private readonly Dictionary<(LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles), (bool Clear, int Hits)> _obstacleClear = new(SameCandidateObstacles.Instance);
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
        internal readonly IReadOnlyList<ChainDimensionLine>? ChainLines = chainLines;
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
        // Подписи, вставшие столбиком/ёлочкой на размещённый текст («ближайший размер»): опора защищена от ремонта.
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
        LayoutLabel[] released = [.. labels.Select((label, i) => roles[i].IgnoresRoom ? label with { StaysInRoom = LayoutLabel.AnyPoint } : label)];
        var batch = new Batch(released, obstacles, roles, indexes ?? [], cache, chainLines);
        PrepareBatch(batch);
        bool truncated = ArrangeBatch(batch, reuseFreeCounts, abortUnresolved);
        return truncated
            ? new LabelLayoutResult([], batch.PermanentUnresolved) { Truncated = true }
            : BuildResult(batch);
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

        if (clear && !IsDimensionLineClear(batch, labelIndex, candidate))
        {
            clear = false;
        }

        batch.ObstacleClear[candidate] = clear;
        return clear;
    }

    private static bool IsDimensionLineClear(Batch batch, int labelIndex, LabelCandidate candidate)
    {
        if (batch.ChainLines is null || batch.ChainLines.Count == 0)
        {
            return true;
        }

        int ownChainId = batch.Labels[labelIndex].ChainId;
        for (int i = 0; i < batch.ChainLines.Count; i++)
        {
            ChainDimensionLine line = batch.ChainLines[i];
            if (line.ChainId == ownChainId && candidate.Row == 0 && candidate.Side > 0)
            {
                continue;
            }

            if (candidate.Frame.Intersects(line.Frame))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBlockedOnlyByDimensionLines(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        if (IsDimensionLineClear(batch, i, candidate) || !HasNeighborGap(batch, i, candidate) || FindPlacedBlocker(batch, candidate, placed) >= 0)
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
        var (competing, _, _) = FindCompetingLabels(batch);
        var ctx = new ArrangementContext
        {
            Order = order,
            Done = new bool[order.Length],
            Competing = competing,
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

        return order;
    }

    private static int SelectNextLabelToPlace(Batch batch, ArrangementContext ctx)
    {
        int first = -1, fewest = int.MaxValue;
        foreach (int i in ctx.Order)
        {
            if (ctx.Done[i] || !AnchorsReady(batch, i, ctx.Done))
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

            if (ctx.FreeCounts[i] < fewest)
            {
                first = i;
                fewest = ctx.FreeCounts[i];
            }
        }

        // A two-short chain has mutual edge anchors; its first anchor follows the original total order.
        return first >= 0 ? first : Array.Find(ctx.Order, i => !ctx.Done[i]);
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
            bool fits = positions.Add(candidate.Position) && HasNeighborGap(batch, i, candidate) && IsObstacleClear(batch, i, candidate);
            candidates.Add(candidate);
            eligible.Add(fits);
            free.Add(fits && FindPlacedBlocker(batch, candidate, placed) < 0);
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
                : FindPlacedBlocker(batch, candidate, placed) < 0;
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
                double along = LabelLayoutConfig.CalculateAlongOffset(LabelLayoutConfig.MaxAlongSteps, label.Width, label.AlongPitch)
                    + (LabelLayoutConfig.MaxRows * label.AlongPitch);
                double row = LabelLayoutConfig.CalculateRowOffset(LabelLayoutConfig.MaxRows, label.Height, label.RowPitch);
                margin = Math.Max(margin, along + row + label.Height); // along already includes W (first step)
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
        if (!followsEdge && (TrySwapColumn(batch, i, placed) || TrySwapNeighbor(batch, i, placed)))
        {
            return;
        }

        LabelCandidate? movedEdge = followsEdge ? edge : null;
        PlaceLabel(batch, i, placed, movedEdge);
        bool fits = LabelClassifier.FitsOnSegment(batch.Labels[i]);
        bool repaired = batch.Placements[i] is null && TryRepairPlacement(batch, i, placed);
        batch.Traces[i].LineFirst = fits
            ? batch.Placements[i] is { Row: not 0 } && batch.Traces[i].Probes > 0
            : repaired;

        if (batch.Placements[i] is null && fits)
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
            LayoutLabel label = batch.Labels[i];
            foreach (int anchor in anchors)
            {
                if (batch.Placements[anchor] is { Row: 0 } moved
                    && Math.Abs(moved.AlongShift) > LabelLayoutConfig.GeometryTolerance)
                {
                    double shift = (moved.Position - label.DefaultPosition).Dot(label.Along);
                    if (Math.Abs(shift) <= LabelLayoutConfig.StackMaxAlongShift(1, label.Width, label.Height) + LabelLayoutConfig.GeometryTolerance)
                    {
                        edgeIndex = anchor;
                        edge = moved;
                        return true;
                    }
                }
            }
        }

        edgeIndex = -1;
        edge = null!;
        return false;
    }

    private static void PlaceLabel(Batch batch, int i, PlanXyIndex placed, LabelCandidate? edge)
    {
        if (edge is not null && TryPlaceMovedEdge(batch, i, out int edgeIndex, out _))
        {
            double shift = (edge.Position - batch.Labels[i].DefaultPosition).Dot(batch.Labels[i].Along);
            LabelCandidate anchor = edge with { AlongShift = shift };
            bool preferColumn = batch.Labels[i].CharCount == batch.Labels[edgeIndex].CharCount;
            if (TryPlaceColumnWithFallback(batch, i, placed, anchor, Math.Max(1, edge.Row + 1), preferColumn))
            {
                return;
            }
        }

        // Длинный текст при коллизии на линии сначала просит подвинуться соседний текст и только потом уходит в ряд.
        bool neighborPending = edge is null && LabelClassifier.FitsOnSegment(batch.Labels[i]);
        foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i))
        {
            if (neighborPending && candidate.Row != 0)
            {
                neighborPending = false;
                if (batch.Traces[i].Probes > 0 && TryRepairPlacement(batch, i, placed, lineOnly: true))
                {
                    return;
                }

                // No free line slot and only a dimension line crosses the default: keep the default rather than leave the line.
                if (IsBlockedOnlyByDimensionLines(batch, i, batch.Defaults[i], placed))
                {
                    batch.Placements[i] = batch.Defaults[i];
                    return;
                }
            }

            if (TryAcceptCandidate(batch, i, candidate, placed))
            {
                batch.Placements[i] = TightenSegmentEnd(batch, i, candidate, placed);
                return;
            }
        }
    }

    // A segment-end slide takes all the room; pull it back to the smallest shift that is still clear.
    private static LabelCandidate TightenSegmentEnd(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        LayoutLabel label = batch.Labels[i];
        if (batch.Roles[i].Kind != LabelKind.Fit || candidate.Row != 0 || candidate.Step != 1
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

    private static bool TryPlaceColumnWithFallback(Batch batch, int i, PlanXyIndex placed, LabelCandidate anchor, int startRow, bool preferColumn)
    {
        // «Ближайший размер»: между краями столбик/ёлочка сначала пробуют размещённый текст своей
        // цепочки с другой стороны вдоль, если он ближе сдвинутого края, — подпись не тянется к дальнему краю.
        if (TryFindNearestOppositeAnchor(batch, i, anchor, out LabelCandidate nearest, out int nearestIndex)
            && TryStackOnNearest(batch, i, placed, nearest, nearestIndex))
        {
            return true;
        }

        LayoutLabel label = batch.Labels[i];
        double shift = anchor.AlongShift;
        AlongDirection edgeDir = shift < 0 ? AlongDirection.Negative : AlongDirection.Positive;

        batch.Traces[i].Role = batch.Roles[i] with { Preferred = edgeDir };

        bool columnStopped = false;
        bool TryColumn(int fromRow, int toRow)
        {
            for (int row = fromRow; row <= toRow; row++)
            {
                LabelCandidate colCandidate = LabelCandidates.CreateColumnCandidate(label, anchor, row);
                if (TryAcceptCandidate(batch, i, colCandidate, placed))
                {
                    return true;
                }

                if (!IsBlockedByOwnChainText(batch, i, colCandidate, placed))
                {
                    columnStopped = true;
                    break;
                }
            }

            return false;
        }

        bool TryHerringbone()
        {
            int row = startRow;
            int index = 0;
            foreach (LabelCandidate hbCandidate in LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row))
            {
                if (index++ == 0)
                {
                    continue;
                }

                if (hbCandidate.AlongShift * shift >= 0 && TryAcceptCandidate(batch, i, hbCandidate, placed))
                {
                    return true;
                }
            }

            return false;
        }

        if (preferColumn)
        {
            if (TryColumn(startRow, startRow))
            {
                return true;
            }

            if (TryHerringbone())
            {
                return true;
            }
        }
        else
        {
            if (TryHerringbone())
            {
                return true;
            }

            if (TryColumn(startRow, startRow))
            {
                return true;
            }
        }

        // Противоположная сторона вдоль ближе, чем ряд startRow+1 и выше со стороны якоря.
        LabelRole originalRole = batch.Roles[i];
        LabelRole fallbackRole = OppositeAlongRole(originalRole, shift);
        batch.Roles[i] = fallbackRole;
        batch.Traces[i].Role = fallbackRole;

        foreach (LabelCandidate ownCandidate in LabelCandidates.EnumerateCandidates(label, fallbackRole, created: null))
        {
            if (TryAcceptCandidate(batch, i, ownCandidate, placed))
            {
                return true;
            }
        }

        batch.Roles[i] = originalRole;
        batch.Traces[i].Role = originalRole with { Preferred = edgeDir };
        return !columnStopped && TryColumn(startRow + 1, LabelLayoutConfig.MaxRows);
    }

    // Размещённый текст своей цепочки с другой стороны вдоль, строго ближе якоря; нулевой сдвиг тоже годится.
    private static bool TryFindNearestOppositeAnchor(Batch batch, int i, LabelCandidate anchor, out LabelCandidate nearest, out int nearestIndex)
    {
        nearest = null!;
        nearestIndex = -1;
        LayoutLabel label = batch.Labels[i];
        int chainId = label.ChainId;
        double anchorDistance = Math.Abs(anchor.AlongShift);
        for (int j = 0; j < batch.Labels.Count; j++)
        {
            if (j == i || batch.Labels[j].ChainId != chainId || batch.Placements[j] is not { } placement)
            {
                continue;
            }

            double shift = (placement.Position - label.DefaultPosition).Dot(label.Along);
            if (shift * anchor.AlongShift > LabelLayoutConfig.GeometryTolerance
                || Math.Abs(shift) + LabelLayoutConfig.GeometryTolerance >= anchorDistance)
            {
                continue;
            }

            nearest = placement;
            nearestIndex = j;
            anchorDistance = Math.Abs(shift);
        }

        return nearestIndex >= 0;
    }

    // Столбик/ёлочка на ближайшем тексте: ряд над ним и выше до MaxRows, помещение не хуже опоры.
    private static bool TryStackOnNearest(Batch batch, int i, PlanXyIndex placed, LabelCandidate nearest, int nearestIndex)
    {
        LayoutLabel label = batch.Labels[i];
        LabelCandidate anchor = nearest with { AlongShift = (nearest.Position - label.DefaultPosition).Dot(label.Along) };
        for (int row = Math.Max(1, nearest.Row + 1); row <= LabelLayoutConfig.MaxRows; row++)
        {
            IEnumerable<LabelCandidate> candidates = LabelLayoutConfig.UsesHerringbone(label.CharCount)
                ? LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row)
                : [LabelCandidates.CreateColumnCandidate(label, anchor, row)];
            foreach (LabelCandidate candidate in candidates)
            {
                if (candidate.OutOfRoom <= nearest.OutOfRoom && TryAcceptCandidate(batch, i, candidate, placed))
                {
                    if (!batch.StackAnchors.TryGetValue(nearestIndex, out List<int>? followers))
                    {
                        batch.StackAnchors[nearestIndex] = followers = [];
                    }

                    followers.Add(i);
                    return true;
                }
            }
        }

        return false;
    }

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

    private static LabelRole OppositeAlongRole(LabelRole role, double edgeShift)
    {
        AlongDirection oppositeDir = edgeShift < 0 ? AlongDirection.Positive : AlongDirection.Negative;
        return role with { Preferred = oppositeDir, LineDirections = oppositeDir, GroupEdge = false };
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
                // Противоположная сторона вдоль ближе, чем ряд 2 и выше: пробуем её сразу после ряда 1.
                if (row == 2)
                {
                    foreach (LabelCandidate candidate in LabelCandidates.EnumerateCandidates(label, OppositeAlongRole(batch.Roles[i], shift), created: null))
                    {
                        yield return candidate;
                    }
                }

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
            : PrioritizeInRoomCandidates(EnumerateColumnCandidates(batch, i), own, batch.Roles[i].AlongPreference);
        foreach (LabelCandidate candidate in candidates)
        {
            yield return candidate;
        }
    }

    internal static IEnumerable<LabelCandidate> PrioritizeInRoomCandidates(List<LabelCandidate> column, IEnumerable<LabelCandidate> own, AlongDirection preferred = AlongDirection.None)
    {
        // Only the row right above the stack outranks own slots; a blocked column must not push the label to a far row.
        // It goes before the first own across shift (line slots stay first) and only in the direction of the shift.
        int nextRow = column.Count == 0 ? 0 : column.Min(candidate => candidate.Row);
        bool IsNear(LabelCandidate candidate) => candidate.Row == nextRow && IsInShiftDirection(candidate, preferred);
        List<LabelCandidate> near = [.. column.Where(IsNear)];
        List<LabelCandidate> far = [.. column.Where(candidate => !IsNear(candidate))];
        bool leadDone = false;
        bool outside = false;
        foreach (LabelCandidate candidate in own)
        {
            if (!leadDone && (candidate.Row > 0 || candidate.OutOfRoom != 0))
            {
                leadDone = true;
                foreach (LabelCandidate lead in EnumerateColumnCandidatesByRoom(near, outside: false))
                {
                    yield return lead;
                }
            }

            if (!outside && candidate.OutOfRoom != 0)
            {
                outside = true;
                // Far column rows outside the room wait until own rows 1-3 (both directions) are tried.
                foreach (LabelCandidate stacked in EnumerateColumnCandidatesByRoom(far, outside: false).Concat(EnumerateColumnCandidatesByRoom(near, outside: true)))
                {
                    yield return stacked;
                }
            }

            yield return candidate;
        }

        if (!leadDone)
        {
            foreach (LabelCandidate lead in EnumerateColumnCandidatesByRoom(near, outside: false))
            {
                yield return lead;
            }
        }

        foreach (LabelCandidate stacked in outside
            ? EnumerateColumnCandidatesByRoom(far, outside: true)
            : EnumerateRestOfColumn(near, far))
        {
            yield return stacked;
        }
    }

    private static bool IsInShiftDirection(LabelCandidate candidate, AlongDirection preferred) =>
        preferred is not (AlongDirection.Negative or AlongDirection.Positive)
        || Math.Abs(candidate.AlongShift) <= LabelLayoutConfig.GeometryTolerance
        || (candidate.AlongShift < 0) == (preferred == AlongDirection.Negative);

    private static IEnumerable<LabelCandidate> EnumerateRestOfColumn(List<LabelCandidate> near, List<LabelCandidate> far) =>
        EnumerateColumnCandidatesByRoom(far, outside: false)
            .Concat(EnumerateColumnCandidatesByRoom(near, outside: true))
            .Concat(EnumerateColumnCandidatesByRoom(far, outside: true));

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
        bool isEdgeColumn = batch.ChainEdges.Contains(column.LockedIndex);
        double shift = isEdgeColumn
            ? (column.Locked.Position - label.DefaultPosition).Dot(label.Along)
            : column.Locked.AlongShift;
        var candidates = new List<LabelCandidate>();
        for (int row = column.MaxRow + 1; row <= LabelLayoutConfig.MaxRows; row++)
        {
            if (Math.Abs(shift) > LabelLayoutConfig.StackMaxAlongShift(row, label.Width, label.Height) + LabelLayoutConfig.GeometryTolerance)
            {
                continue;
            }

            if (LabelLayoutConfig.UsesHerringbone(label.CharCount))
            {
                candidates.AddRange(isEdgeColumn
                    ? LabelCandidates.EnumerateHerringboneCandidates(label, column.Locked, row, shift)
                    : LabelCandidates.EnumerateHerringboneCandidates(label, column.Locked, row));
            }
            else
            {
                candidates.Add(isEdgeColumn
                    ? LabelCandidates.CreateColumnCandidate(label, column.Locked, row, shift)
                    : LabelCandidates.CreateColumnCandidate(label, column.Locked, row));
            }
        }

        return candidates;
    }

    private static bool IsCandidateFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed)
    {
        return IsObstacleClear(batch, i, candidate) && FindPlacedBlocker(batch, candidate, placed) < 0;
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
        bool isEdgeColumn = batch.ChainEdges.Contains(column.LockedIndex);
        bool matchesAlong = isEdgeColumn
            ? Math.Abs((chosen.Position - column.Locked.Position).Dot(label.Along)) <= alongSlack
            : Math.Abs(column.Locked.AlongShift - chosen.AlongShift) <= alongSlack;
        if (column.Locked.Side == chosen.Side && matchesAlong)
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
