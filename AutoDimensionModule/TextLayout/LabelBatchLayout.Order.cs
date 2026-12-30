using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

/// <summary>Очередь подписей: кто размещается следующим и сколько у каждой свободных мест.</summary>
internal static partial class LabelBatchLayout
{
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
        foreach ((LabelCandidate candidate, bool column) in EnumeratePlacementCandidates(batch, i, batch.Created[i]))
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
}
