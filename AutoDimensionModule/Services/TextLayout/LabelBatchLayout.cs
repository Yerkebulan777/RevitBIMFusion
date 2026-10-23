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
        internal readonly Dictionary<int, StackColumn> StackColumns = [];
        internal readonly Dictionary<int, int[]> EdgeAnchors = [];
        internal readonly HashSet<int> ChainEdges = [];
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
        internal int Processed;
    }

    internal static LabelLayoutResult ArrangeLabels(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex>? indexes = null)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        LabelRole[] roles = LabelClassifier.ClassifyLabels(labels);
        LayoutLabel[] released = [.. labels.Select((label, i) => roles[i].IgnoresRoom ? label with { StaysInRoom = LayoutLabel.AnyPoint } : label)];
        var batch = new Batch(released, obstacles, roles, indexes ?? []);
        PrepareBatch(batch);
        ArrangeBatch(batch);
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

    private static void ArrangeBatch(Batch batch)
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
        foreach (int first in order)
        {
            int partner = batch.Roles[first].GroupPartnerIndex;
            if (partner >= 0 && !done[partner] && !batch.ChainEdges.Contains(first) && !batch.EdgeAnchors.ContainsKey(first)
                && batch.Labels[partner].Length > batch.Labels[first].Length)
            {
                PlaceNextLabel(batch, partner, placed, done);
            }

            PlaceNextLabel(batch, first, placed, done);
        }
    }

    private static void PlaceNextLabel(Batch batch, int i, PlanXyIndex placed, bool[] done)
    {
        if (done[i])
        {
            return;
        }

        done[i] = true;
        batch.Traces[i].Rank = batch.Processed++;
        bool followsEdge = TryPlaceMovedEdge(batch, i, out int edgeIndex, out LabelCandidate edge);
        if (!followsEdge && TrySwapColumn(batch, i, placed))
        {
            return;
        }

        LabelCandidate? movedEdge = followsEdge ? edge : null;
        PlaceLabel(batch, i, placed, edgeIndex, movedEdge);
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

    private static void PlaceLabel(Batch batch, int i, PlanXyIndex placed, int edgeIndex, LabelCandidate? edge)
    {
        LayoutLabel label = batch.Labels[i];
        if (edge is not null)
        {
            double shift = (edge.Position - label.DefaultPosition).Dot(label.Along);
            batch.Traces[i].Role = batch.Roles[i] with { Preferred = shift < 0 ? AlongDirection.Negative : AlongDirection.Positive };
            LabelCandidate anchor = edge with { AlongShift = shift };
            for (int row = 1; row <= LabelLayoutConfig.MaxRows; row++)
            {
                IEnumerable<LabelCandidate> above = label.CharCount == batch.Labels[edgeIndex].CharCount
                    ? [LabelCandidates.CreateColumnCandidate(label, anchor, row)]
                    : LabelCandidates.EnumerateHerringboneCandidates(label, anchor, row).Skip(1);
                foreach (LabelCandidate candidate in above)
                {
                    if (candidate.AlongShift * shift >= 0 && TryAcceptCandidate(batch, i, candidate, placed))
                    {
                        return;
                    }
                }
            }

            return;
        }

        IEnumerable<LabelCandidate> own = LabelCandidates.EnumerateCandidates(label, batch.Roles[i], batch.Created[i]);
        IEnumerable<LabelCandidate> candidates = LabelClassifier.FitsOnSegment(label)
            ? own
            : PrioritizeInRoomCandidates(EnumerateColumnCandidates(batch, i), own);
        foreach (LabelCandidate candidate in candidates)
        {
            if (TryAcceptCandidate(batch, i, candidate, placed))
            {
                return;
            }
        }

        if (LabelClassifier.FitsOnSegment(label))
        {
            batch.Placements[i] = batch.Defaults[i];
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
        if (candidate.Row == 0 && role.LineNeighborIndex >= 0 && batch.Placements[role.LineNeighborIndex] is { } neighbor)
        {
            double direction = role.LineDirections == AlongDirection.Positive ? 1 : -1;
            double gap = (neighbor.Frame.Center - candidate.Frame.Center).Dot(batch.Labels[i].Along) * direction;
            if (gap + LabelLayoutConfig.GeometryTolerance < candidate.Frame.HalfWidth + neighbor.Frame.HalfWidth)
            {
                trace.RecordRejection(candidate, role.LineNeighborIndex);
                return false;
            }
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

    private static int FindPlacedBlocker(Batch batch, LabelCandidate candidate, PlanXyIndex placed)
    {
        XyBox reach = candidate.Envelope.Expand(LabelLayoutConfig.GeometryTolerance);
        int blocker = -1;
        placed.Visit(reach, id =>
        {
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
