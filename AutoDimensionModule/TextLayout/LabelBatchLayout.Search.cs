using AutoDimensionModule.Lines;


namespace AutoDimensionModule.TextLayout;

/// <summary>Куда встаёт подпись: порядок поиска, столбики над соседями и первая расстановка.</summary>
internal static partial class LabelBatchLayout
{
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

    private readonly record struct ColumnAttempt(int ProbeRow, int ProbeSide, LowerRowAnchor Match);

    private sealed class ColumnProbeState(Batch batch, int labelIndex, int climbRow)
    {
        private readonly Batch _batch = batch;
        private readonly int _labelIndex = labelIndex;
        private readonly int _climbRow = climbRow;
        private readonly Dictionary<(int Index, int Side), int> _maxTriedRow = [];
        private readonly List<ColumnAttempt> _deferred = [];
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
                    _deferred.Add(new ColumnAttempt(probe.Row, probe.Side, match));
                }
            }

            matches.Sort(CompareLowerRowAnchors);
            return matches;
        }

        internal ColumnAttempt[] DrainDeferredAnchors()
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
            ColumnAttempt[] drained = [.. _deferred];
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

    private enum StepKind
    {
        /// <summary>Свой слот подписи в пределах соседних сегментов.</summary>
        OwnSlot,

        /// <summary>Попытка встать столбиком над соседом своей цепочки.</summary>
        NeighborColumn,

        /// <summary>Дальше идут позиции ряда выше нуля.</summary>
        BeforeRaisedSlot,
    }

    private readonly record struct SearchStep(StepKind Kind, LabelCandidate? Slot = null, ColumnAttempt Column = default);

    // Единственное место, где задан порядок поиска: свои слоты подписи вперемешку со столбиками над соседями.
    // Шаги ленивые: соседи читаются только когда потребитель дошёл до слота.
    private static IEnumerable<SearchStep> EnumerateSearchSteps(Batch batch, int i, ColumnProbeState state, Dictionary<LabelSlotKey, LabelCandidate>? created)
    {
        foreach (LabelCandidate slot in batch.Candidates[i] ?? LabelCandidates.EnumerateCandidates(batch.Labels[i], batch.Roles[i], created))
        {
            if (state.ShouldFlush(slot))
            {
                foreach (ColumnAttempt column in state.DrainDeferredAnchors())
                {
                    yield return new(StepKind.NeighborColumn, Column: column);
                }
            }

            if (slot.Row != 0)
            {
                yield return new(StepKind.BeforeRaisedSlot, slot);
                foreach (LowerRowAnchor match in state.FindPriorityAnchors(slot))
                {
                    yield return new(StepKind.NeighborColumn, Column: new(slot.Row, slot.Side, match));
                }
            }

            state.TrackCandidate(slot);
            if (IsWithinAdjacentSegments(batch, i, slot))
            {
                yield return new(StepKind.OwnSlot, slot);
            }
        }

        foreach (ColumnAttempt column in state.DrainDeferredAnchors())
        {
            yield return new(StepKind.NeighborColumn, Column: column);
        }
    }

    // Первая расстановка: берётся первый свободный шаг поиска. true — обмен уже занёс подпись в индекс.
    private static bool PlaceLabel(Batch batch, int i, PlanXyIndex placed)
    {
        bool isFit = batch.Roles[i].IsFit;
        bool raisedStarted = false;
        bool swapTried = false;
        // Rows 4-5 wait for their own probe here, so a closer slot on the other side gets its turn.
        var state = new ColumnProbeState(batch, i, LabelLayoutConfig.TwoSidedRows);
        foreach (SearchStep step in EnumerateSearchSteps(batch, i, state, batch.Created[i]))
        {
            switch (step.Kind)
            {
                case StepKind.OwnSlot:
                    if (TryAcceptCandidate(batch, i, step.Slot!, placed))
                    {
                        batch.Placements[i] = TightenSegmentEnd(batch, i, step.Slot!, placed);
                        return false;
                    }

                    break;

                case StepKind.NeighborColumn:
                    if (TryPlaceAnchorColumn(batch, i, placed, state, step.Column))
                    {
                        return false;
                    }

                    break;

                case StepKind.BeforeRaisedSlot:
                    if (!raisedStarted)
                    {
                        raisedStarted = true;
                        if (TryTransitionToRaised(batch, i, placed, isFit))
                        {
                            return false;
                        }
                    }

                    if (!swapTried && step.Slot!.Side < 0)
                    {
                        swapTried = true;
                        if (TrySwap(batch, i, placed))
                        {
                            return true;
                        }
                    }

                    break;
            }
        }

        if (!raisedStarted && TryTransitionToRaised(batch, i, placed, isFit))
        {
            return false;
        }

        return !swapTried && TrySwap(batch, i, placed);
    }

    // Все позиции, которые подпись может занять, в порядке поиска: для счёта свободных мест и ремонта.
    private static IEnumerable<(LabelCandidate Candidate, bool IsColumn)> EnumeratePlacementCandidates(
        Batch batch, int i, Dictionary<LabelSlotKey, LabelCandidate>? created = null)
    {
        var state = new ColumnProbeState(batch, i, LabelLayoutConfig.MaxRows);
        foreach (SearchStep step in EnumerateSearchSteps(batch, i, state, created))
        {
            if (step.Kind == StepKind.OwnSlot)
            {
                yield return (step.Slot!, false);
            }
            else if (step.Kind == StepKind.NeighborColumn)
            {
                foreach (var stacked in EnumerateAnchorStackCandidates(batch.Labels[i], state, step.Column))
                {
                    yield return (stacked.Candidate, true);
                }
            }
        }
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

    private static bool TryPlaceAnchorColumn(Batch batch, int i, PlanXyIndex placed, ColumnProbeState state, ColumnAttempt item)
    {
        int anchorIndex = item.Match.Index;
        bool TryAccept(LabelCandidate candidate)
        {
            if (!TryAcceptCandidate(batch, i, candidate, placed))
            {
                return false;
            }

            AddToList(batch.StackAnchors, anchorIndex, i);
            return true;
        }

        bool columnsAbandoned = false;
        int currentRow = -1;
        bool anyOwnBlocked = false;
        foreach ((LabelCandidate candidate, bool isColumn, int row) in EnumerateAnchorStackCandidates(batch.Labels[i], state, item))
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

    // Column candidates first, then herringbone ones; the tags keep the placement loop's per-phase early exits.
    private static IEnumerable<(LabelCandidate Candidate, bool IsColumn, int Row)> EnumerateAnchorStackCandidates(LayoutLabel label, ColumnProbeState state, ColumnAttempt item)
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
}
