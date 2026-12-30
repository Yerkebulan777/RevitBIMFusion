using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

/// <summary>Очередь подписей: кто размещается следующим и сколько у каждой свободных мест.</summary>
internal static partial class LabelBatchLayout
{
    // Позиция из снимка: Free меняется по мере расстановки соседей, Eligible (зазор и стены) — нет.
    private struct FreeSlot
    {
        internal LabelCandidate Candidate;
        // Огибающая с допуском нужна только для отбора кандидатов рядом с изменившейся позицией.
        internal XyBox Reach;
        internal bool Eligible;
        internal bool Free;
        internal bool IsColumn;
    }

    // Снимок свободных кандидатов подписи: при сдвиге одной подписи перепроверяются только позиции рядом.
    // null в Batch.FreeStates — снимок устарел и считается заново.
    private sealed class FreeCountState
    {
        internal FreeSlot[] Slots = [];
        internal int Count;
        internal int StandaloneCount;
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

            if (!ctx.ReuseFreeCounts || batch.FreeStates[i] is null)
            {
                CountFreeCandidates(batch, i, ctx.Placed, ctx.FreeCountIndex);
            }

            eligible.Add(i);
        }

        int best = SelectBestEligibleLabel(batch, eligible);
        return best >= 0 ? best : firstOfKind ?? -1;
    }

    // У всех eligible снимок свободных мест уже посчитан.
    private static int SelectBestEligibleLabel(Batch batch, List<int> eligible)
    {
        HashSet<int> chainsWithPositive = [.. eligible.Where(i => batch.FreeStates[i]!.Count > 0).Select(i => batch.Labels[i].ChainId)];
        int best = -1, fewest = int.MaxValue;
        double nearestColumnShift = double.PositiveInfinity;
        bool hasAnyStandaloneSelected = false;
        foreach (int i in eligible)
        {
            FreeCountState state = batch.FreeStates[i]!;
            int count = state.Count;
            if (count == 0 && chainsWithPositive.Contains(batch.Labels[i].ChainId))
            {
                continue;
            }

            bool hasStandalone = state.StandaloneCount > 0;
            // Column-only labels place after standalone ones in this category and nearest-to-anchor first so leaders nest cleanly.
            if (!hasStandalone && count > 0)
            {
                if (fewest == 0 || hasAnyStandaloneSelected)
                {
                    continue;
                }

                double minShift = GetMinFreeColumnShift(state);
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

    private static double GetMinFreeColumnShift(FreeCountState state)
    {
        double minShift = double.PositiveInfinity;
        foreach (FreeSlot slot in state.Slots)
        {
            if (slot.Free && slot.IsColumn)
            {
                minShift = Math.Min(minShift, Math.Abs(slot.Candidate.AlongShift));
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
                ctx.FreeCountIndex.Visit(oldPlacement.Envelope, neighbor => batch.FreeStates[neighbor] = null);
                ctx.FreeCountIndex.Visit(newPlacement.Envelope, neighbor => batch.FreeStates[neighbor] = null);
            }

            foreach (int dependent in ctx.Dependents[i])
            {
                batch.FreeStates[dependent] = null;
            }

            int group = batch.Roles[i].StackGroupId;
            if (group != 0)
            {
                foreach (int dependent in ctx.StackGroups[group])
                {
                    batch.FreeStates[dependent] = null;
                }
            }

            ctx.Previous[i] = batch.Placements[i];
        }
    }

    private static void CountFreeCandidates(Batch batch, int i, PlanXyIndex placed, PlanXyIndex freeCountIndex)
    {
        if (batch.Candidates[i] is null)
        {
            batch.Candidates[i] = batch.Cache is { } cache
                ? cache.Get(batch.Labels[i], batch.Roles[i], batch.Created[i], out batch.CandidateCounts[i])
                : [.. LabelCandidates.EnumerateCandidates(batch.Labels[i], batch.Roles[i], batch.Created[i])];
        }
        var positionIndices = new Dictionary<LabelPoint, int>();
        var slots = new List<FreeSlot>();
        double tolerance = LabelLayoutConfig.GeometryTolerance;
        XyBox? candidateReach = null;
        int freeCount = 0;
        int standaloneCount = 0;
        foreach ((LabelCandidate candidate, bool column) in EnumeratePlacementCandidates(batch, i))
        {
            if (positionIndices.TryGetValue(candidate.Position, out int existing))
            {
                FreeSlot known = slots[existing];
                if (!column && known.IsColumn)
                {
                    known.IsColumn = false;
                    slots[existing] = known;
                    if (known.Free)
                    {
                        standaloneCount++;
                    }
                }

                continue;
            }

            positionIndices[candidate.Position] = slots.Count;
            XyBox envelope = batch.EnvelopeOf(candidate);
            candidateReach = candidateReach?.Union(envelope) ?? envelope;
            bool fits = HasNeighborGap(batch, i, candidate) && IsObstacleClear(batch, i, candidate);
            bool isFree = fits && FindPlacedBlocker(batch, candidate, placed) < 0;
            slots.Add(new FreeSlot
            {
                Candidate = candidate,
                Reach = envelope.Expand(tolerance),
                Eligible = fits,
                Free = isFree,
                IsColumn = column,
            });
            if (isFree)
            {
                freeCount++;
                if (!column)
                {
                    standaloneCount++;
                }
            }
        }

        batch.FreeStates[i] = new FreeCountState { Slots = [.. slots], Count = freeCount, StandaloneCount = standaloneCount };
        freeCountIndex.Remove(i);
        if (candidateReach is { } reach)
        {
            freeCountIndex.Add(i, reach.Expand(tolerance));
        }
    }

    // Перепроверяются только кандидаты, чья огибающая пересекает старую или новую позицию изменившейся подписи.
    private static void UpdateFreeCount(Batch batch, int i, LabelCandidate oldPlacement, LabelCandidate newPlacement, PlanXyIndex placed)
    {
        if (batch.FreeStates[i] is not { } state)
        {
            return;
        }

        XyBox oldEnvelope = oldPlacement.Envelope;
        XyBox newEnvelope = newPlacement.Envelope;
        for (int k = 0; k < state.Slots.Length; k++)
        {
            ref FreeSlot slot = ref state.Slots[k];
            if (!slot.Eligible || !slot.Reach.Intersects(slot.Free ? newEnvelope : oldEnvelope))
            {
                continue;
            }

            LabelCandidate candidate = slot.Candidate;
            // Свободный кандидат мог быть занят только новой позицией: старая не конфликтовала с ним,
            // иначе он не был бы свободен. Занятому нужен полный пересчёт: он мог освободиться.
            bool free = slot.Free
                ? !LabelGeometry.Conflicts(candidate, newPlacement, batch.EnvelopeOf(candidate), newEnvelope)
                : FindPlacedBlocker(batch, candidate, placed) < 0;
            if (free == slot.Free)
            {
                continue;
            }

            slot.Free = free;
            int delta = free ? 1 : -1;
            state.Count += delta;
            if (!slot.IsColumn)
            {
                state.StandaloneCount += delta;
            }
        }
    }

    private struct FreeCountUpdate : PlanXyIndex.IVisitor
    {
        internal Batch Batch;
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
            UpdateFreeCount(Batch, id, OldPlacement, NewPlacement, Placed);
            return true;
        }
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
}
