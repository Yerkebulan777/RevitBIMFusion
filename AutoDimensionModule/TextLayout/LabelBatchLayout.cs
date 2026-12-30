using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

/// <summary>Раскладка подписей: общие данные, главный цикл и результат.</summary>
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
                    AddToList(batch.ShortNeighbors, left, right);
                    AddToList(batch.ShortNeighbors, right, left);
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

    private static void AddToList(Dictionary<int, List<int>> lists, int key, int value)
    {
        if (!lists.TryGetValue(key, out List<int>? list))
        {
            lists[key] = list = [];
        }

        list.Add(value);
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
