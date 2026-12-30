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

    internal sealed class CandidateCache
    {
        private const int MaxCandidates = 1000000;
        private readonly Dictionary<(LayoutLabel Label, LabelRole Role), (LabelCandidate[] Candidates, int Count)> _entries = [];
        private readonly Dictionary<(LabelCandidate Candidate, IReadOnlyList<LabelQuad> Obstacles), bool> _obstacleClear = new(SameCandidateObstacles.Instance);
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

        internal bool TryGetObstacleClear(LabelCandidate candidate, IReadOnlyList<LabelQuad> obstacles, out bool clear) =>
            _obstacleClear.TryGetValue((candidate, obstacles), out clear);

        internal void SetObstacleClear(LabelCandidate candidate, IReadOnlyList<LabelQuad> obstacles, bool clear)
        {
            if (_obstacleClear.Count < MaxCandidates)
            {
                _obstacleClear[(candidate, obstacles)] = clear;
            }
        }
    }

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, LabelRole[] roles, LabelLayoutWorkspace? workspace, IReadOnlyList<ChainDimensionLine>? chainLines = null)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly (IReadOnlyList<ChainDimensionLine> Lines, PlanXyIndex Index)? DimensionLines = chainLines is { Count: > 0 }
            ? (chainLines, PlanXyIndex.FromQuads([.. chainLines.Select(static line => line.Frame)], LabelLayoutConfig.CalculateSpatialCellSize(labels[0].Height))) : null;
        internal readonly ILookup<int, int> Chains = Enumerable.Range(0, labels.Count).ToLookup(i => labels[i].ChainId);
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly LabelRole[] Roles = roles;
        internal readonly CandidateCache? Cache = workspace?.Candidates;
        internal readonly LabelTrace[] Traces = [.. labels.Select(static _ => new LabelTrace())];
        internal readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes = workspace?.Indexes ?? [];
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
        IReadOnlyList<ChainDimensionLine>? chainLines = null,
        int abortUnresolved = int.MaxValue)
        => ArrangeCore(null, labels, obstacles, reuseFreeCounts: true, abortUnresolved, chainLines);

    // Контрольный вход тестов: тот же решатель без переиспользования свободных рядов (сверка кеша с контролем).
    internal static LabelLayoutResult ArrangeLabels(
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles,
        bool reuseFreeCounts)
        => ArrangeCore(null, labels, obstacles, reuseFreeCounts, int.MaxValue, null);

    /// <summary>Основной вход: workspace держит кеши между симуляциями (PlanEvaluation), решатель сам решает, что в нём хранить.</summary>
    internal static LabelLayoutResult ArrangeLabels(
        LabelLayoutWorkspace workspace,
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles,
        int abortUnresolved = int.MaxValue,
        IReadOnlyList<ChainDimensionLine>? chainLines = null)
        => ArrangeCore(workspace, labels, obstacles, reuseFreeCounts: true, abortUnresolved, chainLines);

    private static LabelLayoutResult ArrangeCore(
        LabelLayoutWorkspace? workspace,
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles,
        bool reuseFreeCounts,
        int abortUnresolved,
        IReadOnlyList<ChainDimensionLine>? chainLines)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
        var batch = new Batch(labels, obstacles, roles, workspace, chainLines);
        PrepareBatch(batch);
        bool truncated = ArrangeBatch(batch, reuseFreeCounts, abortUnresolved);
        return truncated
            ? new LabelLayoutResult([], batch.PermanentUnresolved) { Truncated = true }
            : BuildResult(batch);
    }

    /// <summary>Перевод прошлой раскладки на чуть сдвинувшиеся входы: null — входы разошлись, нужна новая раскладка.</summary>
    internal static LabelLayoutResult? TryAdapt(
        LabelLayoutResult previous,
        IReadOnlyList<LayoutLabel> planned,
        IReadOnlyList<IReadOnlyList<LabelQuad>> plannedObstacles,
        IReadOnlyList<LayoutLabel> labels,
        IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles)
    {
        if (previous.Truncated || planned.Count != labels.Count || planned.Count != previous.Placements.Length
            || planned.Count != plannedObstacles.Count || labels.Count != obstacles.Count
            || planned.Select(static label => (label.ChainId, label.Sequence)).Distinct().Count() != planned.Count)
        {
            return null;
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        bool geometryChanged = false;
        for (int i = 0; i < planned.Count; i++)
        {
            LayoutLabel before = planned[i], after = labels[i];
            string beforeKey = LabelCandidates.BuildTextKey(before);
            if (Math.Abs(before.Length - after.Length) > LabelLayoutConfig.GeometryTolerance
                || (before.Origin - after.Origin).Length > LabelLayoutConfig.GeometryTolerance
                || (before.DefaultPosition - after.DefaultPosition).Length > LabelLayoutConfig.GeometryTolerance
                || before with { ChainKey = "", Length = after.Length, Origin = after.Origin, DefaultPosition = after.DefaultPosition }
                    != after with { ChainKey = "" }
                || !plannedObstacles[i].SequenceEqual(obstacles[i]) || keys.ContainsKey(beforeKey))
            {
                return null;
            }

            keys.Add(beforeKey, LabelCandidates.BuildTextKey(after));
            geometryChanged |= before.Length != after.Length || before.Origin != after.Origin || before.DefaultPosition != after.DefaultPosition;
        }

        if (keys.Values.Distinct(StringComparer.Ordinal).Count() != keys.Count)
        {
            return null;
        }

        if (previous.Placements.Any(candidate => candidate is not null && !keys.ContainsKey(candidate.TextKey))
            || previous.Plans.Any(plan => plan.TextKeys.Any(key => !keys.ContainsKey(key))
                || plan.Chosen.Any(candidate => candidate is not null && !keys.ContainsKey(candidate.TextKey))))
        {
            return null;
        }

        var rebased = new Dictionary<string, LabelCandidate>(StringComparer.Ordinal);
        if (geometryChanged)
        {
            if (previous.UnresolvedCount != 0 || previous.Placements.Any(static candidate => candidate is null))
            {
                return null;
            }

            LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
            if (!roles.SequenceEqual(LabelClassifier.ClassifyLabels(planned)))
            {
                return null;
            }

            for (int i = 0; i < planned.Count; i++)
            {
                LabelCandidate candidate = previous.Placements[i]!;
                if (candidate.TextKey != LabelCandidates.BuildTextKey(planned[i]))
                {
                    return null;
                }
                LayoutLabel label = labels[i];
                LabelCandidate adjusted = LabelCandidates.RebaseCandidate(label, candidate, candidate.Position + (labels[i].DefaultPosition - planned[i].DefaultPosition));
                if (adjusted.HasLeader != candidate.HasLeader
                    || (roles[i].IsFit && adjusted.Row == 0 && adjusted.Step > 0 && !adjusted.IsNeighborLine
                        && !LabelCandidates.FitsAlongSegment(label, (adjusted.Position - label.DefaultPosition).Dot(label.Along), adjusted.Step)))
                {
                    return null;
                }
                rebased.Add(candidate.TextKey, adjusted);
            }

            LabelCandidate[] before = [.. previous.Placements.Select(static candidate => candidate!)];
            LabelCandidate[] after = [.. before.Select(candidate => rebased[candidate.TextKey])];
            if (after.Where((candidate, i) => !HasNeighborGap(labels, roles, after, i, candidate)).Any()
                || LabelGeometry.CountConflicts(before, (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, plannedObstacles[i])) != 0
                || LabelGeometry.CountConflicts(after, (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, obstacles[i])) != 0)
            {
                return null;
            }
        }

        LabelCandidate? Remap(LabelCandidate? candidate) => candidate is null ? null
            : geometryChanged ? rebased[candidate.TextKey] : candidate with { TextKey = keys[candidate.TextKey] };

        return previous with
        {
            Placements = [.. previous.Placements.Select(Remap)],
            Components = [.. previous.Plans.Select(plan => plan with
            {
                TextKeys = [.. plan.TextKeys.Select(key => keys[key])],
                Chosen = [.. plan.Chosen.Select(Remap)],
            })],
        };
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
                double minAlong = k == 0
                    ? double.NegativeInfinity
                    : Math.Min(GetSegmentStart(current, current.Along), GetSegmentStart(batch.Labels[sequence[k - 1]], current.Along));
                double maxAlong = k == sequence.Length - 1
                    ? double.PositiveInfinity
                    : Math.Max(GetSegmentEnd(current, current.Along), GetSegmentEnd(batch.Labels[sequence[k + 1]], current.Along));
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
    }

    private static double GetSegmentStart(LayoutLabel label, LabelPoint along) => label.Origin.Dot(along) - (label.Length * 0.5);

    private static double GetSegmentEnd(LayoutLabel label, LabelPoint along) => label.Origin.Dot(along) + (label.Length * 0.5);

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

        PullFarLabelsCloser(batch, ctx.Placed);
        return false;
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

    private static void PlaceNextLabel(Batch batch, int i, PlanXyIndex placed, bool[] done)
    {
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
        int byObstacle = 0, byPlaced = 0;
        for (int i = 0; i < batch.Placements.Length; i++)
        {
            string key = batch.Defaults[i].TextKey;
            if (batch.Placements[i] is { } candidate)
            {
                placedKeys.Add(key);
                placedChosen.Add(candidate);
                continue;
            }

            unresolvedKeys.Add(key);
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
            components.Add(new LabelComponentPlan(unresolvedKeys, new LabelCandidate?[unresolvedKeys.Count], reason));
        }

        int candidateCount = Enumerable.Range(0, batch.Created.Length)
            .Sum(i => Math.Max(batch.Created[i]?.Count ?? 0, batch.CandidateCounts[i]));

        return new LabelLayoutResult(batch.Placements, unresolvedKeys.Count, components, batch.ObstacleHits, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount, batch.Traces);
    }
}
