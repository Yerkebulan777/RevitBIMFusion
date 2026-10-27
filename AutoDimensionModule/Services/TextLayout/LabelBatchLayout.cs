using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private readonly record struct StackColumn(LabelCandidate Locked, int MaxRow, int LockedIndex);

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, LabelRole[] roles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> indexes)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly LabelRole[] Roles = roles;
        internal readonly LabelTrace[] Traces = [.. labels.Select(static _ => new LabelTrace())];
        internal readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes = indexes;
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly LabelCandidate[]?[] Candidates = new LabelCandidate[labels.Count][];
        internal readonly Dictionary<int, StackColumn> StackColumns = [];
        internal readonly Dictionary<int, int[]> EdgeAnchors = [];
        internal readonly HashSet<int> ChainEdges = [];
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
        internal int Processed;
    }

    internal static LabelLayoutResult ArrangeLabels(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex>? indexes = null, bool reuseFreeCounts = true)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
        LayoutLabel[] released = [.. labels.Select((label, i) => roles[i].IgnoresRoom ? label with { StaysInRoom = LayoutLabel.AnyPoint } : label)];
        var batch = new Batch(released, obstacles, roles, indexes ?? []);
        PrepareBatch(batch);
        ArrangeBatch(batch, reuseFreeCounts);
        return BuildResult(batch);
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
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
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
        var boxes = batch.Obstacles[labelIndex];
        return batch.Indexes[boxes].Visit(candidate.Box, id =>
        {
            if (!boxes[id].Intersects(candidate.Frame))
            {
                return true;
            }

            batch.Checks++;
            return false;
        });
    }

    private static void ArrangeBatch(Batch batch, bool reuseFreeCounts)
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
        var (competing, _, _) = FindCompetingLabels(batch);
        var freeCountIndex = new PlanXyIndex(LabelLayoutConfig.CalculateSpatialCellSize(batch.Labels[0].Height));
        List<int>[] freeCountDependents = FindFreeCountDependents(batch);
        ILookup<int, int> stackGroups = Enumerable.Range(0, batch.Labels.Count)
            .Where(i => batch.Roles[i].StackGroupId != 0).ToLookup(i => batch.Roles[i].StackGroupId);
        int[] freeCounts = [.. Enumerable.Repeat(-1, order.Length)];
        var previous = new LabelCandidate?[order.Length];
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
                    int free = 0;
                    batch.Candidates[i] ??= [.. LabelCandidates.EnumerateCandidates(batch.Labels[i], batch.Roles[i], batch.Created[i])];
                    var positions = new HashSet<LabelPoint>();
                    XyBox? candidateReach = null;
                    foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i))
                    {
                        candidateReach = candidateReach?.Union(candidate.Envelope) ?? candidate.Envelope;
                        if (positions.Add(candidate.Position) && HasNeighborGap(batch, i, candidate) && IsCandidateFree(batch, i, candidate, placed))
                        {
                            free++;
                        }
                    }

                    freeCounts[i] = free;
                    freeCountIndex.Remove(i);
                    if (candidateReach is { } reach)
                    {
                        freeCountIndex.Add(i, reach.Expand(LabelLayoutConfig.GeometryTolerance));
                    }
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

            PlaceNextLabel(batch, first, placed, done);
            freeCountIndex.Remove(first);
            for (int i = 0; i < previous.Length; i++)
            {
                if (ReferenceEquals(previous[i], batch.Placements[i]) && i != first)
                {
                    continue;
                }

                // Removal can free a candidate just as insertion can block it; unresolved labels occupy their default.
                freeCountIndex.Visit((previous[i] ?? batch.Defaults[i]).Envelope, neighbor => { freeCounts[neighbor] = -1; });
                freeCountIndex.Visit((batch.Placements[i] ?? batch.Defaults[i]).Envelope, neighbor => { freeCounts[neighbor] = -1; });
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
        }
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
            TryRepairPlacement(batch, i, placed);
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

    private static bool IsCandidateFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed) =>
        IsObstacleClear(batch, i, candidate) && FindPlacedBlocker(batch, candidate, placed) < 0;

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

    private static bool HasNeighborGap(Batch batch, int i, LabelCandidate candidate)
    {
        LabelRole role = batch.Roles[i];
        if (candidate.Row != 0 || role.LineNeighborIndex < 0 || batch.Placements[role.LineNeighborIndex] is not { } neighbor)
        {
            return true;
        }

        double direction = role.LineDirections == AlongDirection.Positive ? 1 : -1;
        double gap = (neighbor.Frame.Center - candidate.Frame.Center).Dot(batch.Labels[i].Along) * direction;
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
        XyBox reach = candidate.Envelope.Expand(LabelLayoutConfig.GeometryTolerance);
        int blocker = -1;
        placed.Visit(reach, id =>
        {
            if (id == ignored)
            {
                return true;
            }

            LabelCandidate occupied = batch.Placements[id] ?? batch.Defaults[id];
            if (!occupied.Envelope.Intersects(reach))
            {
                return true;
            }

            batch.PlacedConflictChecks++;
            if (!LabelGeometry.Conflicts(candidate, occupied))
            {
                return true;
            }

            blocker = id;
            return false;
        });
        return blocker;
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

        int candidateCount = batch.Created.Sum(static created => created?.Count ?? 0);

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount, batch.Traces);
    }
}
