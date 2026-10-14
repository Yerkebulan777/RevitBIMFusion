using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelBatchLayout
{
    private readonly record struct StackColumn(LabelCandidate Locked, int MaxRow, int LockedIndex);

    private sealed class Batch(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles, LabelRole[] roles)
    {
        internal readonly IReadOnlyList<LayoutLabel> Labels = labels;
        internal readonly IReadOnlyList<IReadOnlyList<LabelQuad>> Obstacles = obstacles;
        internal readonly LabelCandidate[] Defaults = new LabelCandidate[labels.Count];
        internal readonly LabelCandidate? [] Placements = new LabelCandidate? [labels.Count];
        internal readonly LabelRole[] Roles = roles;
        internal readonly LabelTrace[] Traces = [.. labels.Select(static _ => new LabelTrace())];
        internal readonly IReadOnlyList<XyBox>[] ObstacleRejected = new IReadOnlyList<XyBox>[labels.Count];
        internal readonly Dictionary<IReadOnlyList<LabelQuad>, PlanXyIndex> Indexes = [];
        internal readonly Dictionary<string, LabelCandidate>[] Created = new Dictionary<string, LabelCandidate>[labels.Count];
        internal readonly Dictionary<int, StackColumn> StackColumns = [];
        internal readonly Dictionary<int, int[]> EdgeAnchors = [];
        internal readonly HashSet<int> ChainEdges = [];
        internal long Checks;
        internal long PlacedConflictChecks;
        internal int OversizedObstacleCount;
    }

    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<IReadOnlyList<LabelQuad>> obstacles)
    {
        if (labels.Count == 0)
        {
            return new LabelLayoutResult([], 0, []);
        }

        LabelRole[] roles = LabelClassifier.Classify(labels);
        LayoutLabel[] released = [.. labels.Select((label, i) => roles[i].IgnoresRoom ? label with { StaysInRoom = LayoutLabel.AnyPoint } : label)];
        var batch = new Batch(released, obstacles, roles);
        Prepare(batch);
        Place(batch);
        return BuildResult(batch);
    }

    private static void Prepare(Batch batch)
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
            if (!LabelClassifier.IsFit(batch.Labels[sequence[1]]))
            {
                batch.EdgeAnchors[sequence[1]] = [sequence[0]];
            }

            if (!LabelClassifier.IsFit(batch.Labels[sequence[^2]]))
            {
                batch.EdgeAnchors.TryGetValue(sequence[^2], out int[]? anchors);
                batch.EdgeAnchors[sequence[^2]] = [.. anchors ?? [], sequence[^1]];
            }
        }

        for (var i = 0; i < batch.Labels.Count; i++)
        {
            LabelCandidate staff = LabelCandidates.Default(batch.Labels[i]);
            batch.Defaults[i] = staff;
            batch.Created[i] = new Dictionary<string, LabelCandidate> { { staff.CandidateKey, staff } };
            batch.ObstacleRejected[i] = [];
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

            var index = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(batch.Labels[i].Height));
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

    private static void Place(Batch batch)
    {
        int[] order = [.. Enumerable.Range(0, batch.Labels.Count)];

        Array.Sort(order, (left, right) =>
        {
            int fit = LabelClassifier.IsFit(batch.Labels[right]).CompareTo(LabelClassifier.IsFit(batch.Labels[left]));
            if (fit != 0)
            {
                return fit;
            }

            // Края вне помещения всех цепочек — раньше остальных коротких: при коллизии место наружу за краем.
            // Колонка края — RowShort, поэтому LineShort с IgnoresRoom — сам край.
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

            // Половина ставится от своего края. Край цепочки занимает место вдоль линии.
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

        var placed = new PlanXyIndex(LabelLayoutConfig.SpatialCellSize(batch.Labels[0].Height));
        var done = new bool[order.Length];
        foreach (int first in order)
        {
            // Пара коротких: длинный текст — первым; остальной порядок не трогаем.
            int partner = batch.Roles[first].GroupPartnerIndex;
            if (partner >= 0 && !done[partner] && !batch.ChainEdges.Contains(first) && !batch.EdgeAnchors.ContainsKey(first)
                && batch.Labels[partner].Length > batch.Labels[first].Length)
            {
                PlaceOne(batch, partner, placed, done);
            }

            PlaceOne(batch, first, placed, done);
        }
    }

    private static void PlaceOne(Batch batch, int i, PlanXyIndex placed, bool[] done)
    {
        if (done[i])
        {
            return;
        }

        done[i] = true;
        bool followsEdge = TryMovedEdge(batch, i, out int edgeIndex, out LabelCandidate edge);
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
            RememberColumn(batch, i, chosen);
            // Напарник из пары не нашёл места раньше — пробуем над только что поставленным.
            if (partnerDone && batch.Placements[partner] is null && !TryMovedEdge(batch, partner, out _, out _))
            {
                placed.Remove(partner);
                if (!TryBeside(batch, partner, chosen, placed))
                {
                    placed.Add(partner, batch.Defaults[partner].Envelope);
                }
            }
        }
        else if (!(partnerDone && batch.Placements[partner] is { } anchor && TryBeside(batch, i, anchor, placed)))
        {
            // Неразмещённая подпись остаётся на штатном месте в Revit.
            placed.Add(i, batch.Defaults[i].Envelope);
        }
    }

    // Над уже стоящим напарником: столбик или ёлочка выше его ряда, до MaxRows. Не хуже напарника по помещению, как в TrySwapColumn.
    private static bool TryBeside(Batch batch, int i, LabelCandidate anchor, PlanXyIndex placed)
    {
        LayoutLabel label = batch.Labels[i];
        List<XyBox> rejected = batch.ObstacleRejected[i] as List<XyBox> ?? [];
        for (int row = Math.Max(1, anchor.Row + 1); row <= LabelLayoutConfig.MaxRows; row++)
        {
            IEnumerable<LabelCandidate> candidates = LabelLayoutConfig.UsesHerringbone(label.CharCount)
                ? LabelCandidates.HerringboneCandidates(label, anchor, row)
                : [LabelCandidates.ColumnCandidate(label, anchor, row)];
            foreach (LabelCandidate candidate in candidates)
            {
                if (candidate.OutOfRoom <= anchor.OutOfRoom && TryAccept(batch, i, candidate, placed, rejected))
                {
                    placed.Add(i, candidate.Envelope);
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryMovedEdge(Batch batch, int i, out int edgeIndex, out LabelCandidate edge)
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
        var rejected = new List<XyBox>(8);
        batch.ObstacleRejected[i] = rejected;
        LayoutLabel label = batch.Labels[i];
        if (edge is not null)
        {
            // Фактический сдвиг края важнее помещения и роли соседа; столбик выравнивается по позиции текста.
            double shift = (edge.Position - label.DefaultPosition).Dot(label.Along);
            batch.Traces[i].Role = batch.Roles[i] with { Preferred = shift < 0 ? AlongDirection.Negative : AlongDirection.Positive };
            LabelCandidate anchor = edge with { AlongShift = shift };
            for (int row = 1; row <= LabelLayoutConfig.MaxRows; row++)
            {
                IEnumerable<LabelCandidate> above = label.CharCount == batch.Labels[edgeIndex].CharCount
                    ? [LabelCandidates.ColumnCandidate(label, anchor, row)]
                    : LabelCandidates.HerringboneCandidates(label, anchor, row).Skip(1);
                foreach (LabelCandidate candidate in above)
                {
                    if (candidate.AlongShift * shift >= 0 && TryAccept(batch, i, candidate, placed, rejected))
                    {
                        return;
                    }
                }
            }

            return;
        }

        IEnumerable<LabelCandidate> own = LabelCandidates.Enumerate(label, batch.Roles[i], batch.Created[i]);
        IEnumerable<LabelCandidate> candidates = LabelClassifier.IsFit(label)
            ? own
            : RoomFirst(ColumnCandidates(batch, i), own);
        foreach (LabelCandidate candidate in candidates)
        {
            if (TryAccept(batch, i, candidate, placed, rejected))
            {
                return;
            }
        }

        // Fit: вдоль занято — штатная всё равно в модели; держим её препятствием для следующих.
        if (LabelClassifier.IsFit(label))
        {
            batch.Placements[i] = batch.Defaults[i];
        }
    }

    // Столбик встаёт перед своими того же уровня: внутри помещения раньше, чем снаружи. Свои места упорядочены по кольцу,
    // поэтому ближнее место вне помещения может стоять раньше дальнего внутри; столбик снаружи — перед первым таким местом.
    private static IEnumerable<LabelCandidate> RoomFirst(List<LabelCandidate> column, IEnumerable<LabelCandidate> own)
    {
        foreach (LabelCandidate candidate in ColumnSide(column, outside: false))
        {
            yield return candidate;
        }

        bool outside = false;
        foreach (LabelCandidate candidate in own)
        {
            if (!outside && candidate.OutOfRoom != 0)
            {
                outside = true;
                foreach (LabelCandidate stacked in ColumnSide(column, outside: true))
                {
                    yield return stacked;
                }
            }

            yield return candidate;
        }

        if (!outside)
        {
            foreach (LabelCandidate stacked in ColumnSide(column, outside: true))
            {
                yield return stacked;
            }
        }
    }

    private static IEnumerable<LabelCandidate> ColumnSide(List<LabelCandidate> column, bool outside)
    {
        for (int i = 0; i < column.Count; i++)
        {
            if ((column[i].OutOfRoom != 0) == outside)
            {
                yield return column[i];
            }
        }
    }

    private static List<LabelCandidate> ColumnCandidates(Batch batch, int i)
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
                candidates.AddRange(LabelCandidates.HerringboneCandidates(label, column.Locked, row));
            }
            else
            {
                candidates.Add(LabelCandidates.ColumnCandidate(label, column.Locked, row));
            }
        }

        return candidates;
    }

    // Столбик из двух: выноски не дают второму встать выше первого, потому что он дальше по сдвигу.
    // Второй занимает ряд первого, первый — ряд выше (ряд выше, чем у соседа, выносками не пересекается).
    // Ёлочка: те же ряды, сдвиг — колонка или ±AlongPitch (как HerringboneCandidates).
    private static bool TrySwapColumn(Batch batch, int i, PlanXyIndex placed)
    {
        int group = batch.Roles[i].StackGroupId;
        if (group == 0
            || !batch.StackColumns.TryGetValue(group, out StackColumn column)
            || column.Locked.Row < 1
            || column.MaxRow != column.Locked.Row
            || column.MaxRow >= LabelLayoutConfig.MaxRows
            || ColumnCandidates(batch, i).Any(candidate => IsFree(batch, i, candidate, placed)))
        {
            return false;
        }

        int j = column.LockedIndex;
        LabelCandidate old = column.Locked;
        placed.Remove(j);
        foreach (LabelCandidate near in SwapNear(batch.Labels[i], old))
        {
            LabelCandidate far = LabelCandidates.ColumnCandidate(batch.Labels[j], near, old.Row + 1);
            if (near.OutOfRoom > old.OutOfRoom || far.OutOfRoom > old.OutOfRoom || !IsFree(batch, i, near, placed))
            {
                continue;
            }

            placed.Add(i, near.Envelope);
            batch.Placements[i] = near;
            if (IsFree(batch, j, far, placed))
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

    private static IEnumerable<LabelCandidate> SwapNear(LayoutLabel label, LabelCandidate locked) =>
        LabelLayoutConfig.UsesHerringbone(label.CharCount)
            ? LabelCandidates.HerringboneCandidates(label, locked, locked.Row)
            : [LabelCandidates.ColumnCandidate(label, locked, locked.Row)];

    private static bool IsFree(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed) =>
        IsObstacleClear(batch, i, candidate) && PlacedBlocker(batch, candidate, placed) < 0;

    private static void RememberColumn(Batch batch, int i, LabelCandidate chosen)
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

        // Колонка — тот же сдвиг; ёлочка — в пределах одного шага AlongPitch.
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

    private static bool TryAccept(Batch batch, int i, LabelCandidate candidate, PlanXyIndex placed, List<XyBox> rejected)
    {
        LabelTrace trace = batch.Traces[i];
        LabelRole role = batch.Roles[i];
        if (candidate.Row == 0 && role.LineNeighborIndex >= 0 && batch.Placements[role.LineNeighborIndex] is { } neighbor)
        {
            double direction = role.LineDirections == AlongDirection.Positive ? 1 : -1;
            double gap = (neighbor.Frame.Center - candidate.Frame.Center).Dot(batch.Labels[i].Along) * direction;
            // WHY: свободная рамка за длинным соседом всё равно перепрыгивает через его размер.
            if (gap + LabelLayoutConfig.GeometryTolerance < candidate.Frame.HalfWidth + neighbor.Frame.HalfWidth)
            {
                trace.Reject(candidate, role.LineNeighborIndex);
                return false;
            }
        }

        if (!IsObstacleClear(batch, i, candidate))
        {
            if (rejected.Count < 8)
            {
                rejected.Add(candidate.Box);
            }

            trace.Reject(candidate, -1);
            return false;
        }

        int blocker = PlacedBlocker(batch, candidate, placed);
        if (blocker >= 0)
        {
            trace.Reject(candidate, blocker);
            return false;
        }

        batch.Placements[i] = candidate;
        return true;
    }

    // Id уже стоящей подписи, с которой конфликтует место, иначе −1.
    private static int PlacedBlocker(Batch batch, LabelCandidate candidate, PlanXyIndex placed)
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
        bool obstacleBlocked = false;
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
            obstacleBlocked |= batch.ObstacleRejected[i] is { Count: > 0 };
        }

        var components = new List<LabelComponentPlan>(2);
        if (placedKeys.Count > 0)
        {
            components.Add(new LabelComponentPlan(placedKeys, placedChosen, LabelSolveStatus.Feasible));
        }

        if (unresolvedKeys.Count > 0)
        {
            LabelRejectReason reason = obstacleBlocked ? LabelRejectReason.ObstacleBlocked : LabelRejectReason.NoCandidate;
            components.Add(new LabelComponentPlan(unresolvedKeys, unresolvedChosen, LabelSolveStatus.Unresolved, reason));
        }

        int candidateCount = batch.Created.Sum(static created => created?.Count ?? 0);

        return new LabelLayoutResult(batch.Placements, unresolved, components, batch.Checks, candidateCount, batch.PlacedConflictChecks, batch.OversizedObstacleCount, batch.Traces);
    }
}
