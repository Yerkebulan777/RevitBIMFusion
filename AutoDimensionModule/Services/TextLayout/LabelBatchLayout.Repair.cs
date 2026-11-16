using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

/// <summary>Ремонт размещения: подпись просит соседний текст сдвинуться; счётчики проб считаются только для коллизий текст-текст.</summary>
internal static partial class LabelBatchLayout
{
    private static bool TryRepairPlacement(Batch batch, int i, PlanXyIndex placed, bool lineOnly = false)
    {
        var alternatives = new Dictionary<int, List<LabelCandidate>>();
        var moves = new List<(LabelCandidate Candidate, int OwnStep, int Blocker, LabelCandidate Alternative, int BlockerStep)>();
        int ownSteps = 0;
        foreach (LabelCandidate candidate in EnumeratePlacementCandidates(batch, i, cache: false))
        {
            if ((lineOnly && candidate.Row != 0) || !IsObstacleClear(batch, i, candidate))
            {
                continue;
            }

            int blocker = FindPlacedBlocker(batch, candidate, placed);
            if (blocker < 0 || batch.Placements[blocker] is null || HasPlacedDependents(batch, blocker)
                || FindPlacedBlocker(batch, candidate, placed, blocker) >= 0)
            {
                continue;
            }

            if (!alternatives.TryGetValue(blocker, out List<LabelCandidate>? options))
            {
                alternatives.Add(blocker, options = FindBlockerAlternatives(batch, blocker, placed));
            }

            for (int step = 0; step < options.Count; step++)
            {
                if (!LabelGeometry.Conflicts(candidate, options[step]))
                {
                    moves.Add((candidate, ownSteps, blocker, options[step], step));
                }
            }

            ownSteps++;
        }

        // Подпись с меньшим числом проб двигается первой, пока счётчики не сравняются; дальше — поочерёдно.
        int ownProbes = batch.Traces[i].Probes;
        foreach (var move in moves
            .OrderBy(move => Math.Max(ownProbes + move.OwnStep, batch.Traces[move.Blocker].Probes + move.BlockerStep))
            .ThenBy(static move => move.OwnStep + move.BlockerStep)
            .ThenBy(static move => move.OwnStep))
        {
            LabelCandidate old = batch.Placements[move.Blocker]!;
            batch.Placements[move.Blocker] = move.Alternative;
            bool valid = HasNeighborGap(batch, i, move.Candidate);
            for (int j = 0; valid && j < batch.Labels.Count; j++)
            {
                if (batch.Roles[j].LineNeighborIndex == move.Blocker && batch.Placements[j] is { } neighbor)
                {
                    valid = HasNeighborGap(batch, j, neighbor);
                }
            }

            if (!valid)
            {
                batch.Placements[move.Blocker] = old;
                continue;
            }

            placed.Remove(move.Blocker);
            placed.Add(move.Blocker, move.Alternative.Envelope);
            batch.Placements[i] = move.Candidate;
            int group = batch.Roles[move.Blocker].StackGroupId;
            if (group != 0)
            {
                batch.StackColumns[group] = new StackColumn(move.Alternative, move.Alternative.Row, move.Blocker);
            }

            batch.Traces[i].SwappedWith = move.Blocker;
            batch.Traces[move.Blocker].SwappedWith = i;
            // Вытесненный сосед ушёл со своего места ради этой подписи: долг линии записывается и ему.
            batch.Traces[move.Blocker].LineFirst = true;
            batch.Traces[i].Probes += move.OwnStep + 1;
            batch.Traces[move.Blocker].Probes += move.BlockerStep + 1;
            return true;
        }

        // Неудачный проход только по линии не считается: те же альтернативы посчитает полный проход.
        if (!lineOnly)
        {
            batch.Traces[i].Probes += ownSteps;
            foreach (KeyValuePair<int, List<LabelCandidate>> options in alternatives)
            {
                batch.Traces[options.Key].Probes += options.Value.Count;
            }
        }

        return false;
    }

    private static List<LabelCandidate> FindBlockerAlternatives(Batch batch, int blocker, PlanXyIndex placed)
    {
        string current = batch.Placements[blocker]!.CandidateKey;
        var options = new List<LabelCandidate>();
        foreach (LabelCandidate alternative in EnumeratePlacementCandidates(batch, blocker, cache: false))
        {
            if (alternative.CandidateKey != current && IsObstacleClear(batch, blocker, alternative)
                && HasNeighborGap(batch, blocker, alternative)
                && FindPlacedBlocker(batch, alternative, placed, blocker) < 0)
            {
                options.Add(alternative);
            }
        }

        return options;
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
                || (batch.EdgeAnchors.TryGetValue(j, out int[]? anchors) && anchors.Contains(i))
                || (batch.StackAnchors.TryGetValue(j, out List<int>? stackFollowers) && stackFollowers.Contains(i)))
            {
                return true;
            }
        }

        return false;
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
                bool room = near.OutOfRoom > old.OutOfRoom || far.OutOfRoom > old.OutOfRoom;
                int blocker = room || !IsObstacleClear(batch, i, near) ? -1 : FindPlacedBlocker(batch, near, placed);
                (batch.Traces[i].SwapRejected ??= []).Add((near, blocker, false, room));
                continue;
            }

            placed.Add(i, near.Envelope);
            batch.Placements[i] = near;
            if (!IsCandidateFree(batch, j, far, placed))
            {
                int blocker = !IsObstacleClear(batch, j, far) ? -1 : FindPlacedBlocker(batch, far, placed);
                (batch.Traces[i].SwapRejected ??= []).Add((far, blocker, true, false));
            }
            else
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

    // A short neighbour outside the label's stack already moved into a row toward it (e.g. 250 pushed over 45).
    // The label takes the neighbour's slot and the neighbour moves one row up aligned over it: a column whose
    // lower row belongs to the nearer origin, so leaders nest instead of crossing, and no side-by-side texts.
    private static bool TrySwapNeighbor(Batch batch, int i, PlanXyIndex placed)
    {
        int group = batch.Roles[i].StackGroupId;
        if ((group != 0 && batch.StackColumns.ContainsKey(group)) || !batch.ShortNeighbors.TryGetValue(i, out List<int>? neighbors))
        {
            return false;
        }

        LayoutLabel label = batch.Labels[i];
        foreach (int n in neighbors)
        {
            int toward = batch.Labels[n].Sequence > label.Sequence ? -1 : 1;
            if (batch.Placements[n] is not { Row: > 0 } old
                || old.Row >= LabelLayoutConfig.MaxRows
                || old.AlongShift * toward <= LabelLayoutConfig.GeometryTolerance
                || HasPlacedDependents(batch, n))
            {
                continue;
            }

            double shift = (old.Position - label.DefaultPosition).Dot(label.Along);
            if (Math.Abs(shift) > LabelLayoutConfig.StackMaxAlongShift(old.Row, label.Width, label.Height) + LabelLayoutConfig.GeometryTolerance)
            {
                continue;
            }

            LayoutLabel other = batch.Labels[n];
            placed.Remove(n);
            IEnumerable<LabelCandidate> nearSlots = LabelLayoutConfig.UsesHerringbone(label.CharCount)
                ? LabelCandidates.EnumerateHerringboneCandidates(label, old, old.Row, shift)
                : [LabelCandidates.CreateColumnCandidate(label, old, old.Row, shift)];
            foreach (LabelCandidate near in nearSlots)
            {
                LabelCandidate far = LabelCandidates.CreateColumnCandidate(other, near, old.Row + 1, (near.Position - other.DefaultPosition).Dot(other.Along));
                if (near.OutOfRoom > old.OutOfRoom || far.OutOfRoom > old.OutOfRoom || !IsCandidateFree(batch, i, near, placed))
                {
                    continue;
                }

                placed.Add(i, near.Envelope);
                batch.Placements[i] = near;
                if (IsCandidateFree(batch, n, far, placed))
                {
                    placed.Add(n, far.Envelope);
                    batch.Placements[n] = far;
                    int otherGroup = batch.Roles[n].StackGroupId;
                    if (otherGroup != 0)
                    {
                        batch.StackColumns[otherGroup] = new StackColumn(far, far.Row, n);
                    }

                    RecordColumnPlacement(batch, i, near);
                    batch.Traces[i].SwappedWith = n;
                    batch.Traces[n].SwappedWith = i;
                    return true;
                }

                placed.Remove(i);
                batch.Placements[i] = null;
            }

            placed.Add(n, old.Envelope);
        }

        return false;
    }

    private static IEnumerable<LabelCandidate> CanSwapNearColumn(LayoutLabel label, LabelCandidate locked) =>
        LabelLayoutConfig.UsesHerringbone(label.CharCount)
            ? LabelCandidates.EnumerateHerringboneCandidates(label, locked, locked.Row)
            : [LabelCandidates.CreateColumnCandidate(label, locked, locked.Row)];
}
