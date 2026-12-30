using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;
using static AutoDimensionModule.Merging.RoomMergePair;

namespace AutoDimensionModule.Merging;

internal static class RoomLineMerger
{
    private static double MergeEnvelopeFt => UnitManager.MmToFoot(Math.Max(
        DimensionThresholds.CollinearGapMm,
        DimensionThresholds.MergeMaxPerpMm * 2) + 1);

    public static List<DimLine> MergeInsideRoom(
        IReadOnlyList<DimLine> roomLines,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom = false,
        Func<DimLine, bool>? occupiedOutsideRoom = null)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeFixedPoint(visibleLines, context, alongGapMm, perpMm, smallRoom, occupiedOutsideRoom);
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    public static List<DimLine> MergeAcrossRooms(IReadOnlyList<DimLine> rawLines, DimLineContext context)
        => MergeAcrossRoomsCore(rawLines, context, exhaustive: false);

    // Full greedy schedule is the differential oracle for the bound-based search.
    internal static List<DimLine> MergeAcrossRoomsExhaustively(IReadOnlyList<DimLine> rawLines, DimLineContext context)
        => MergeAcrossRoomsCore(rawLines, context, exhaustive: true);

    private static List<DimLine> MergeAcrossRoomsCore(IReadOnlyList<DimLine> rawLines, DimLineContext context, bool exhaustive)
    {
        (List<DimLine> visible, List<DimLine> invisible) = SeparateInvisible(rawLines);
        List<DimLine> lines = ScoreInitialLines(visible, context);
        DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
            "Factors (higher is better): line gap own area stepDens meanDens clash prop mass crowd; pair Rooms Overlap Shift Collinearity Common EndGap WallBetween Duplicates Center; "
            + "stay reasons: offset, gap, wall, pair-score, line-score, upper-bound; a line row shows count per reason and the nearest miss; factor detail of rejected pairs is in the stay rows");
        bool log = DimLineJournal.IsStageLogEnabled(DimLineStyles.CrossMerge);
        var counts = new MergeCounts(exhaustive);

        var removed = new List<DimLine>();
        DimLine ApplyStep(JoinOption step)
        {
            DimLine left = lines[step.Head];
            DimLine right = lines[step.Partner];
            DimLine merged = step.Line with { TraceId = context.TraceIds.Allocate(left.TraceId, right.TraceId) };
            if (log)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                    "#" + left.TraceId + "+#" + right.TraceId + "→#" + merged.TraceId + " " + step.Kind
                    + " score " + DimLineScore.FormatValue(step.Total) + " (line " + DimLineScore.FormatValue(step.Score.Total) + " + pair " + DimLineScore.FormatValue(step.Pair.Total) + ")"
                    + DescribeSideChoice(left, right, step.Line, context)
                    + DescribeAxisChoice(left, right, step.Line, step.Rung)
                    + (step.Misses?.Invoke() is { Length: > 0 } misses ? " rejected: " + misses : string.Empty));
            }

            removed.Add(left);
            removed.Add(right);
            lines.RemoveAt(step.Partner);
            lines.RemoveAt(step.Head);
            return merged;
        }

        while (FindBestMerge(lines, context, counts) is JoinOption best)
        {
            DimLine merged = ApplyStep(best);
            // The trial appended each intermediate result at the end. Replay only a complete group.
            if (best.FollowUps is { } steps)
            {
                foreach (JoinOption step in steps)
                {
                    lines.Add(merged);
                    merged = ApplyStep(step);
                }
            }

            lines.Add(merged);
            List<DimLine> refreshed = exhaustive
                ? context.RefreshCrowding(lines)
                : context.RefreshCrowding(lines, removed, merged);
            counts.TrackRefresh(lines, refreshed);
            lines = refreshed;
            lines.Sort(LineScoreComparer);
            removed.Clear();
            // Common and crossings can change globally. Reopen even previously pruned pairs.
        }

        if (log)
        {
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                $"Merge evaluations: cheap {counts.Cheap}, full {counts.Full}, reused {counts.Reused}, proven pruned {counts.Pruned}; source full {visible.Count}");
            LogFinalStays(lines, counts);
        }

        // DimStep.Dimensions resolves duplicates in input order. Keep the order by score at insertion
        // independent of the live parent ranking, then measure the final set afresh.
        lines.Sort((left, right) => LineScoreComparer.Compare(counts.Original(left), counts.Original(right)));
        return
        [
            // Candidate scores were measured against intermediate line sets; final lines are rescored in full against the final set.
            .. context.Rescore(lines),
            .. invisible.Select(context.WithWallAxisGap),
        ];
    }

    private static List<DimLine> ScoreInitialLines(IReadOnlyList<DimLine> visible, DimLineContext context)
    {
        // Merged candidates re-measure crowding and crossings against the current set; source lines start with the full set.
        List<DimLine> lines = context.Score(visible);
        lines.Sort(LineScoreComparer);
        return lines;
    }

    private sealed class MergePassState(List<DimLine> lines, DimLineContext context, MergeCounts counts, MergePassState? source = null)
    {
        internal List<DimLine> Lines { get; } = lines;
        internal DimLineContext Context { get; } = context;
        internal MergeCounts Counts { get; } = counts;
        internal PlanXyIndex Index { get; } = source?.Index ?? new(MergeEnvelopeFt);
        internal int[]? TrialIndices { get; } = source is null ? null : new int[source.Lines.Count];
        internal SupportUsage Supports { get; } = SupportUsage.FromLines(lines);
        internal List<DimLine> Neighbours { get; } = [];
        internal List<DimLine> CrowdingNeighbours { get; } = [];
        internal double MaxOutlineHeightFt { get; } = lines.Select(static line => line.Score?.OutlineHeightFt ?? 0).DefaultIfEmpty().Max();
        internal List<PlanWallAxes.Axis> OpposingObstacles { get; } = [];
    }

    private static MergePassState CreatePass(List<DimLine> lines, DimLineContext context, MergeCounts counts, MergePassState? source = null)
    {
        // The exhaustive test oracle always builds its own index.
        if (counts.Exhaustive)
        {
            source = null;
        }

        var state = new MergePassState(lines, context, counts, source);
        // A trial keeps the surviving lines in original order. The appended group is
        // always a parent, never a neighbour, so the original spatial index is sufficient.
        if (source is not null && state.TrialIndices is { } indices)
        {
            int next = 0;
            for (int i = 0; i < source.Lines.Count; i++)
            {
                indices[i] = next < lines.Count - 1 && ReferenceEquals(source.Lines[i], lines[next]) ? next++ : -1;
            }

            // If the trial order changes, rebuild rather than dropping unmapped neighbours.
            return next == lines.Count - 1 ? state : CreatePass(lines, context, counts);
        }

        for (int i = 0; i < lines.Count; i++)
        {
            state.Index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, MergeEnvelopeFt));
        }

        return state;
    }

    private static JoinOption? FindBestMerge(List<DimLine> lines, DimLineContext context, MergeCounts counts)
    {
        MergePassState state = CreatePass(lines, context, counts);
        List<MergeCandidate> candidates = BuildMergeCandidates(state, collectStays: false);
        if (!counts.Exhaustive)
        {
            candidates.Sort(static (left, right) => right.UpperBound.CompareTo(left.UpperBound));
        }

        var options = new List<JoinOption>();
        double maximum = double.NegativeInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            MergeCandidate candidate = candidates[i];
            // The bound is above any skipped total, so a candidate below the tie band of the best can never win or tie.
            if (!counts.Exhaustive && candidate.UpperBound < maximum - DimensionThresholds.DimLineScoreTieShare)
            {
                counts.Pruned += candidates.Count - i;
                break;
            }

            if (EvaluatePairOption(state, candidate, collectStays: false, out _) is JoinOption option)
            {
                options.Add(option);
                maximum = Math.Max(maximum, option.Total);
            }
        }

        if (options.Count == 0)
        {
            CollectFinalStays(state);
            return null;
        }

        JoinOption winner = SelectBestMerge(options)!.Value;
        if (!ShouldReverseWinner(winner.Line, context))
        {
            return winner;
        }

        // Only the winning pair pays for revalidation. Never reopen the search after a flip.
        MergeCandidate selected = candidates.First(c => c.Head == winner.Head && c.Partner == winner.Partner);
        DimLine left = lines[winner.Head];
        DimLine right = lines[winner.Partner];
        DimLine bestParent = LineScoreComparer.Compare(left, right) <= 0 ? left : right;
        var spec = new AxisSpec(winner.FrameOffset, winner.Kind, false, winner.Range, Reverse: true);
        AxisAttempt reversed = EvaluateAxis(state, selected, bestParent, spec);
        return reversed.Option is { } valid
            ? valid with { Rung = winner.Rung, Misses = winner.Misses }
            : winner;
    }

    private static void CollectFinalStays(MergePassState state)
    {
        if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.CrossMerge))
        {
            return;
        }

        state.Counts.StartPass();
        List<MergeCandidate> candidates = BuildMergeCandidates(state, collectStays: true);
        foreach (MergeCandidate candidate in candidates)
        {
            if (EvaluatePairOption(state, candidate, collectStays: true, out StayReason? why) is null && why is not null)
            {
                state.Counts.NoteStay(state.Lines[candidate.Head].TraceId, state.Lines[candidate.Partner].TraceId, why);
            }
        }
    }

    private static JoinOption? EvaluatePairOption(MergePassState state, MergeCandidate candidate, bool collectStays, out StayReason? rejectWhy)
    {
        CachedPair cached = candidate.Cached;
        MergeFrame pair = cached.Pair;
        DimLine left = state.Lines[candidate.Head];
        DimLine right = state.Lines[candidate.Partner];
        DimLine bestParent = LineScoreComparer.Compare(left, right) <= 0 ? left : right;
        double bestParentPerp = ReferenceEquals(bestParent, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;

        var budget = new MergeAxisBudget();
        double frontLimit = UnitManager.MmToFoot(DimensionThresholds.MergeFrontLineClearanceMm);
        AxisAttempt mid = EvaluateAxis(state, candidate, bestParent, new(pair.MidPerpOffset, cached.Kind, collectStays));
        budget.Record(mid.Option?.Total);
        if (mid.Option is { } midOption && budget.Done)
        {
            rejectWhy = null;
            return midOption with { Rung = "mid" };
        }

        FrontLine midFront = FrontClearance(state, candidate, mid.Axis, frontLimit);
        bool sameAsMid = Math.Abs(bestParentPerp - pair.MidPerpOffset) <= SegmentMergePredicate.AlmostEqualTolerance;
        AxisAttempt parent = sameAsMid
            ? mid
            : EvaluateAxis(state, candidate, bestParent, new(bestParentPerp, cached.Kind, collectStays));
        if (!sameAsMid)
        {
            budget.Record(parent.Option?.Total);
        }

        if (!sameAsMid && parent.Option is { } parentOption && budget.Done)
        {
            rejectWhy = null;
            return parentOption with { Rung = "parent" };
        }

        FrontLine parentFront = sameAsMid ? midFront : FrontClearance(state, candidate, parent.Axis, frontLimit);
        double otherPerp = ReferenceEquals(bestParent, pair.Frame) ? pair.ItemPerpOffset : pair.Frame.PerpOffset;
        bool otherTried = Math.Abs(otherPerp - pair.MidPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance
            && Math.Abs(otherPerp - bestParentPerp) > SegmentMergePredicate.AlmostEqualTolerance;
        AxisAttempt other = otherTried
            ? EvaluateAxis(state, candidate, bestParent, new(otherPerp, cached.Kind, collectStays))
            : default;
        if (otherTried)
        {
            budget.Record(other.Option?.Total);
            if (budget.Done && other.Option is { } otherWinner)
            {
                rejectWhy = null;
                return otherWinner with { Rung = "other" };
            }
        }

        FrontLine otherFront = otherTried ? FrontClearance(state, candidate, other.Axis, frontLimit) : new(frontLimit, 0);
        // The near-parents rule adds the wall floor axis as one more candidate; it competes with the others on the same terms.
        (bool floorRule, double? floorPerp, string? floorMiss) = RoomMergePair.FindWallFloorOffset(pair, state.Context.GapWalls);
        if (floorPerp is double existing && !IsExtraOffset(pair, existing))
        {
            floorPerp = null;
        }

        AxisAttempt floor = floorPerp is double floorAt
            ? EvaluateAxis(state, candidate, bestParent, new(floorAt, cached.Kind + " shift", collectStays))
            : default;
        if (floorPerp.HasValue)
        {
            budget.Record(floor.Option?.Total);
            if (floor.Option is { Total: >= MergeAxisBudget.StopScore } floorWinner)
            {
                rejectWhy = null;
                return floorWinner with { Rung = "floor" };
            }
        }

        FrontLine floorFront = floorPerp is not null ? FrontClearance(state, candidate, floor.Axis, frontLimit) : new(frontLimit, 0);
        // The journal shows which axis won and what each axis scored (gate score; "!" and the distance in mm when a dimension line ahead blocks it).
        string Rung(string rung) => DescribeRung(rung,
            DescribeAxisScore(mid.Option, midFront, frontLimit),
            sameAsMid ? "=mid" : DescribeAxisScore(parent.Option, parentFront, frontLimit),
            otherTried ? DescribeAxisScore(other.Option, otherFront, frontLimit) : "=other")
            + (floorPerp is null ? "" : " floor=" + DescribeAxisScore(floor.Option, floorFront, frontLimit));

        // Compare line scores in one orientation. Clearance breaks ties only.
        bool parentsDiffer = DimLineScore.Compare(left.Score!.Value, right.Score!.Value) != 0;
        JoinOption? baseline = mid.Option;
        double clearance = midFront.Distance;
        void Consider(JoinOption? next, FrontLine front)
        {
            if (next is not { } option)
            {
                return;
            }

            if (baseline is not { } current || option.Total > current.Total
                || (option.Total == current.Total && (front.Distance > clearance
                    || (front.Distance == clearance && parentsDiffer && CompareTiedOptions(current, option) > 0))))
            {
                baseline = option;
                clearance = front.Distance;
            }
        }

        if (!sameAsMid)
        {
            Consider(parent.Option, parentFront);
        }

        Consider(other.Option, otherFront);
        Consider(floor.Option, floorFront);
        string winner = "baseline";
        if (!budget.Done)
        {
            var search = new MergeAxisSearch(pair, state.Context, state.Lines, left, right, state.OpposingObstacles)
            {
                Best = baseline?.Line,
                HasValidGeometry = mid.Axis is not null || parent.Axis is not null || other.Axis is not null || floor.Axis is not null,
            };
            foreach (var trial in search.Additional(floorPerp))
            {
                AxisAttempt attempt = EvaluateAxis(state, candidate, bestParent,
                    new(trial.Offset, cached.Kind, collectStays, trial.Range));
                budget.Record(attempt.Option?.Total);
                if (attempt.Option is { } option && (baseline is null || option.Total > baseline.Value.Total))
                {
                    winner = trial.Kind;
                    baseline = option;
                    search.Best = option.Line;
                }

                if (budget.Done)
                {
                    break;
                }
            }
        }

        if (baseline is { } chosen)
        {
            rejectWhy = null;
            if (!DimLineJournal.IsStageLogEnabled(DimLineStyles.CrossMerge))
            {
                return chosen;
            }

            // Capture only rejected coordinates, not the four scored axis attempts for every pair.
            Func<string>? misses = null;
            if (mid.Option is null || parent.Option is null || (otherTried && other.Option is null)
                || (floorPerp.HasValue && floor.Option is null))
            {
                misses = DescribeRejectedAxes(state, candidate, bestParent,
                    mid.Option is null ? pair.MidPerpOffset : null,
                    !sameAsMid && parent.Option is null ? bestParentPerp : null,
                    otherTried && other.Option is null ? otherPerp : null,
                    floor.Option is null ? floorPerp : null);
            }

            return chosen with { Rung = Rung(winner), Misses = misses };
        }

        // Under the near-parents rule the floor axis replaces the full-limit wall shift, which would move the line far from both parents.
        StayReason? wallFallbackWhy = floorRule && collectStays ? floor.Why ?? StayReason.Shift("floor " + floorMiss) : null;
        if (!floorRule && mid.Axis is null && parent.Axis is null)
        {
            JoinOption? wallFallback = TryEvaluateWallShiftFallback(state, candidate, bestParent, collectStays, out wallFallbackWhy);
            if (wallFallback is not null)
            {
                rejectWhy = null;
                return wallFallback;
            }
        }

        rejectWhy = collectStays ? CombineRejections(mid.Why, sameAsMid ? null : parent.Why, wallFallbackWhy) : null;
        return null;
    }

    private static Func<string> DescribeRejectedAxes(MergePassState state, MergeCandidate candidate, DimLine bestParent,
        double? mid, double? parent, double? other, double? floor)
        => () =>
        {
            var parts = new List<string>();
            void Note(string name, double? offset)
            {
                if (offset is double perp)
                {
                    AxisAttempt attempt = EvaluateAxis(state, candidate, bestParent, new(perp, candidate.Cached.Kind, true));
                    parts.Add(name + " " + DescribeMiss(attempt.Why));
                }
            }

            Note("mid", mid);
            Note("parent", parent);
            Note("other", other);
            Note("floor", floor);
            return string.Join("; ", parts);
        };

    private static JoinOption? TryEvaluateWallShiftFallback(MergePassState state, MergeCandidate candidate, DimLine bestParent, bool collectStays, out StayReason? shiftWhy)
    {
        MergeFrame pair = candidate.Cached.Pair;
        RoomLineCornerJoin.AxisSpan middle = pair.CreateSpanAtOffset(pair.MidPerpOffset);
        JoinOption? best = null;
        StayReason? combinedWhy = null;
        foreach (int side in (ReadOnlySpan<int>)[1, -1])
        {
            (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = RoomMergePair.TryShiftPlanAxis(pair, middle, state.Context.GapWalls, state.Context.Own, side);
            if (shifted is RoomLineCornerJoin.AxisSpan axis)
            {
                AxisAttempt attempt = EvaluateAxis(state, candidate, bestParent,
                    new(axis.PerpOffset, candidate.Cached.Kind + " shift", collectStays));
                if (attempt.Option is { } option)
                {
                    if (best is null || option.Total > best.Value.Total + 1e-9)
                    {
                        best = option;
                    }

                    if (option.Total >= MergeAxisBudget.StopScore)
                    {
                        break;
                    }
                }
                else if (attempt.Why is { } attemptWhy)
                {
                    combinedWhy = StayReason.Append(combinedWhy, attemptWhy, "; ");
                }
            }
            else if (miss is { Length: > 0 })
            {
                combinedWhy = StayReason.Append(combinedWhy, StayReason.Shift(miss), ", ");
            }
        }

        shiftWhy = best is null && collectStays ? combinedWhy : null;
        return best;
    }

    private static StayReason? CombineRejections(StayReason? first, StayReason? second, StayReason? third)
    {
        StayReason?[] attempts = [first, second, third];
        StayReason? primary = attempts.FirstOrDefault(static reason => reason is not null);
        if (primary is null)
        {
            return null;
        }

        var reasons = attempts.OfType<StayReason>().GroupBy(static reason => reason.Text);
        return primary with
        {
            Text = string.Join("; ", reasons.Select(static group => group.Count() == 1 ? group.Key : group.Key + " x" + group.Count())),
        };
    }

    private static AxisAttempt EvaluateAxis(MergePassState state, MergeCandidate candidate, DimLine bestParent, AxisSpec spec)
    {
        AxisAttempt attempt = EvaluateSingleAxis(state, candidate, bestParent, spec);
        if (attempt.Option is not { } first || !HasOccupant(first.Line.Span, state.Neighbours))
        {
            return attempt;
        }

        // Keep the pair's ranking. An occupied axis is eligible only with a complete, validated
        // sequence on that axis. Extending the span can bring more lines into the group.
        var lines = new List<DimLine>(state.Lines);
        var steps = new List<JoinOption>();
        JoinOption current = first;
        while (true)
        {
            lines.RemoveAt(current.Partner);
            lines.RemoveAt(current.Head);
            DimLine joined = current.Line;
            lines.Add(joined);
            MergePassState? trial = null;
            JoinOption? next = null;
            int blocked = 0;
            for (int i = 0; i < lines.Count - 1; i++)
            {
                DimLine other = lines[i];
                if (!OverlapsAxis(joined.Span, other))
                {
                    continue;
                }

                blocked = other.TraceId;
                trial ??= CreatePass(lines, state.Context, new MergeCounts(state.Counts.Exhaustive), state);
                CachedPair cached = GetOrCreatePair(other, joined, trial.Context, trial.Counts);
                if (cached.Reject is not null)
                {
                    continue;
                }

                MergeFrame pair = cached.Pair;
                DimPairScore score = CompletePairScore(cached.BasePair, cached.FacesShare, pair, other, joined, trial.Supports, includeDetails: false);
                var extra = new MergeCandidate(i, lines.Count - 1, cached, score, 0);
                var fixedAxis = new AxisSpec(pair.Frame.PerpOffset, cached.Kind, false,
                    Reverse: pair.Frame.ShiftNormal.DotProduct(joined.ShiftNormal) < 0);
                if (EvaluateSingleAxis(trial, extra, joined, fixedAxis).Option is { } valid && OverlapsAxis(first.Line.Span, valid.Line))
                {
                    next = valid;
                    break;
                }
            }

            if (trial is null)
            {
                return attempt with { Option = first with { FollowUps = steps } };
            }

            if (next is not { } accepted)
            {
                StayReason? why = spec.CollectStays
                    ? StayReason.Axis(DimLineLogText.FormatFeetAsWholeMm(first.FrameOffset), "occupied by #" + blocked)
                    : null;
                return new(null, attempt.Axis, why);
            }

            steps.Add(accepted);
            current = accepted;
        }
    }

    internal static bool HasOccupant(RoomLineCornerJoin.AxisSpan axis, List<DimLine> lines)
    {
        foreach (DimLine line in lines)
        {
            if (line.Weight != BoundaryWeight.Invisible && OverlapsAxis(axis, line))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool OverlapsAxis(RoomLineCornerJoin.AxisSpan axis, DimLine other)
    {
        if (!VectorHelper.IsParallel(axis.Direction, other.Direction))
        {
            return false;
        }

        // Project the two endpoints directly, without constructing temporary Revit XYZs.
        // IsParallel allows small angles, so both ends must lie on the axis.
        const double tolerance = SegmentMergePredicate.AlmostEqualTolerance;
        double normal = other.ShiftNormal.DotProduct(axis.ShiftNormal) * other.PerpOffset - axis.PerpOffset;
        double slope = other.Direction.DotProduct(axis.ShiftNormal);
        if (Math.Abs(normal + slope * other.AlongMin) > tolerance || Math.Abs(normal + slope * other.AlongMax) > tolerance)
        {
            return false;
        }

        double offset = other.ShiftNormal.DotProduct(axis.Direction) * other.PerpOffset;
        double scale = other.Direction.DotProduct(axis.Direction);
        double start = offset + scale * other.AlongMin;
        double end = offset + scale * other.AlongMax;
        return Math.Min(axis.AlongMax, Math.Max(start, end)) - Math.Max(axis.AlongMin, Math.Min(start, end)) > tolerance;
    }

    private static AxisAttempt EvaluateSingleAxis(MergePassState state, MergeCandidate candidate, DimLine bestParent, AxisSpec spec)
    {
        CachedPair cached = candidate.Cached;
        MergeFrame pair = cached.Pair;
        RoomLineCornerJoin.AxisSpan frameAxis = pair.CreateSpanAtOffset(spec.PerpInFrame);
        DimLine left = state.Lines[candidate.Head];
        DimLine right = state.Lines[candidate.Partner];
        // The scoring rectangle can start on an own wall or on an axis moved back by the front floor.
        double pad = DimLineCrowding.ObstaclePadFt(frameAxis.Length) + UnitManager.MmToFoot(DimensionThresholds.OwnWallMaxMm + DimensionThresholds.MergeFrontFloorMm);
        CollectNeighbours(state, RoomLineCornerJoin.CreatePaddedBounds(frameAxis, pad), candidate.Head, candidate.Partner);
        var (chosenAxis, offset, axisMiss) = EvaluatePlanMergeAxis(pair, spec.PerpInFrame, state.Context, state.Neighbours,
            spec.Range, spec.Reverse, ownRange: cached.OwnRange);
        spec = spec with { PerpInFrame = offset };
        if (axisMiss is not null)
        {
            StayReason? why = spec.CollectStays ? StayReason.Axis(DimLineLogText.FormatFeetAsWholeMm(spec.PerpInFrame), axisMiss) : null;
            return new(null, null, why);
        }

        DimLineCrowding.PreparedLine? scored = GetOrScoreMergedLine(state, candidate, chosenAxis, spec, out StayReason? reject);
        if (scored is not { } prepared)
        {
            return new(null, chosenAxis, reject);
        }

        double crowdingPad = prepared.WallDepthFt + Math.Abs(prepared.OwnAxisFt - prepared.Line.PerpOffset) + state.MaxOutlineHeightFt;
        IReadOnlyList<DimLine> crowdingNeighbours = state.Neighbours;
        if (crowdingPad + Math.Abs(offset - frameAxis.PerpOffset) > pad)
        {
            CollectNeighbours(state, RoomLineCornerJoin.CreatePaddedBounds(prepared.Line.Span, crowdingPad),
                candidate.Head, candidate.Partner, state.CrowdingNeighbours);
            crowdingNeighbours = state.CrowdingNeighbours;
        }

        DimLine joined = DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, state.Neighbours, crowdingNeighbours);
        StayReason? scoreWhy = MergeScoreGate.Evaluate(joined.Score!.Value, candidate.Pair, pair.HasOpposingShift);
        if (scoreWhy is not null)
        {
            return new(null, chosenAxis, spec.CollectStays ? scoreWhy : null);
        }

        double axisOffsetFt = Math.Abs(joined.ProjectInto(bestParent).PerpOffset - bestParent.PerpOffset);
        var option = new JoinOption(
            candidate.Head,
            candidate.Partner,
            Math.Min(left.TraceId, right.TraceId),
            Math.Max(left.TraceId, right.TraceId),
            joined,
            spec.Kind,
            candidate.Pair,
            bestParent.Score!.Value.Total,
            Math.Round(UnitManager.FootToMm(axisOffsetFt), 3), FrameOffset: offset, Range: spec.Range);
        return new(option, chosenAxis, null);
    }

    private static DimLineCrowding.PreparedLine? GetOrScoreMergedLine(MergePassState state, MergeCandidate candidate,
        RoomLineCornerJoin.AxisSpan axis, AxisSpec spec, out StayReason? reject)
    {
        reject = null;
        CachedPair cached = candidate.Cached;
        var key = (spec.PerpInFrame, spec.Reverse);
        // Only geometry and its bound survive a pass. Recheck the current pair score even on a cache hit.
        (DimLineScore Upper, DimLineCrowding.PreparedLine Prepared) entry = default;
        bool hit = !state.Counts.Exhaustive && cached.PreparedAxes.TryGetValue(key, out entry);
        DimLine? built = hit ? null : BuildPlanLine(cached.Pair, axis, state.Context.GapWalls);
        if (!state.Counts.Exhaustive)
        {
            if (built is not null)
            {
                entry.Upper = state.Context.CalculateMergeScoreUpperBound(built);
            }

            if (MergeScoreGate.Evaluate(entry.Upper, candidate.Pair, cached.Pair.HasOpposingShift) is { } upperReject)
            {
                if (spec.CollectStays)
                {
                    reject = upperReject.AsUpperBound(DescribePair(state.Lines[candidate.Head], state.Lines[candidate.Partner]));
                }

                return null;
            }
        }

        if (built is null)
        {
            if (!spec.CollectStays)
            {
                state.Counts.Reused++;
            }

            return entry.Prepared;
        }

        if (!spec.CollectStays)
        {
            state.Counts.Full++;
        }

        DimLine scored = state.Context.PrepareAndScoreLine(built, includeTextRows: false);
        DimLineCrowding.PreparedLine prepared = DimLineCrowding.Prepare(scored, state.Context.GapObstacles);
        if (!state.Counts.Exhaustive)
        {
            cached.PreparedAxes.Add(key, (entry.Upper, prepared));
        }

        return prepared;
    }

    private static string DescribeMiss(StayReason? why)
        => why is null ? "?" : why.Kind == StayKind.Axis || why.Detail.Length == 0 ? why.Text : why.Code + " " + why.Detail;

    private static string DescribeRung(string rung, string mid, string parent, string other)
        => rung + " mid=" + mid + " parent=" + parent + " other=" + other;

    private static string DescribeAxisScore(JoinOption? option, FrontLine front, double limit)
        => (option is { } o ? DimLineScore.FormatValue(o.Score.Total) : "none")
            + (front.Distance >= limit ? "" : "!" + Math.Round(UnitManager.FootToMm(front.Distance)) + " t" + front.TraceId);

    private static string DescribeAxisChoice(DimLine left, DimLine right, DimLine merged, string? rung)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        double Mm(double perpFoot) => Math.Round(UnitManager.FootToMm(perpFoot));
        return $" axis-mm parents {Mm(pair.Frame.PerpOffset)}/{Mm(pair.ItemPerpOffset)} mid {Mm(pair.MidPerpOffset)} merged {Mm(merged.ProjectInto(pair.Frame).PerpOffset)} via {rung ?? "wall-fallback"}";
    }

    private static string DescribeSideChoice(DimLine left, DimLine right, DimLine merged, DimLineContext context)
    {
        string text = $" n[{FormatNormal(left)} {FormatNormal(right)} -> {FormatNormal(merged)}]";
        if (!DimLineJournal.IsDebugEnabled(DimStep.CrossMerge))
        {
            return text;
        }

        string Gap(RoomLineCornerJoin.AxisSpan span)
        {
            int mm = context.MeasureGapMm(span);
            return mm == int.MaxValue ? "open" : mm.ToString(CultureInfo.InvariantCulture);
        }

        return text + $" side-gap-mm {FormatNormal(merged)}={Gap(merged.Span)} {FormatNormal(merged.Span.Reversed.ShiftNormal)}={Gap(merged.Span.Reversed)}";
    }

    private static string FormatNormal(DimLine line) => FormatNormal(line.ShiftNormal);

    private static string FormatNormal(XYZ normal) => $"{normal.X:0.##},{normal.Y:0.##}";

    // Distance from the axis to the nearest parallel dimension line ahead (and its TraceId), capped at limit (= clear). Only lines of at least MergeFrontLineMinLengthMm,
    // in front along the shift normal and overlapping the axis count. Lines facing the same way (they could merge with this one), lines on the axis itself,
    // walls, columns, shorter lines and lines behind do not.
    private static FrontLine FrontClearance(MergePassState state, MergeCandidate candidate, RoomLineCornerJoin.AxisSpan? axis, double limit)
    {
        if (axis is not RoomLineCornerJoin.AxisSpan span)
        {
            return new(limit, 0);
        }

        double minLength = UnitManager.MmToFoot(DimensionThresholds.MergeFrontLineMinLengthMm);
        double nearest = limit;
        int nearestTrace = 0;
        state.Index.Visit(RoomLineCornerJoin.CreatePaddedBounds(span, limit), k =>
        {
            DimLine other = state.Lines[k];
            if (k == candidate.Head || k == candidate.Partner || other.Length < minLength || !VectorHelper.IsParallel(span.Direction, other.Direction)
                || other.ShiftNormal.DotProduct(span.ShiftNormal) >= 0)
            {
                return;
            }

            (double overlap, double ahead) = RoomMergePair.AheadAndOverlap(span, other);
            if (overlap > SegmentMergePredicate.AlmostEqualTolerance && ahead > SegmentMergePredicate.AlmostEqualTolerance)
            {
                if (ahead < nearest)
                {
                    nearest = ahead;
                    nearestTrace = other.TraceId;
                }
            }
        });

        return new(nearest, nearestTrace);
    }

    private static void CollectNeighbours(MergePassState state, XyBox crossingBounds, int head, int partner, List<DimLine>? into = null)
    {
        List<DimLine> neighbours = into ?? state.Neighbours;
        neighbours.Clear();
        state.Index.Visit(crossingBounds, k =>
        {
            int i = state.TrialIndices?[k] ?? k;
            if (i >= 0 && i != head && i != partner)
            {
                neighbours.Add(state.Lines[i]);
            }
        });
    }

    private static List<MergeCandidate> BuildMergeCandidates(MergePassState state, bool collectStays)
    {
        var candidates = new List<MergeCandidate>();
        var near = new List<int>();
        bool recordStats = !collectStays;
        List<DimLine> lines = state.Lines;
        for (int head = 0; head < lines.Count; head++)
        {
            DimLine left = lines[head];
            CollectNearbyCandidates(state.Index, RoomLineCornerJoin.CreatePaddedBounds(left.Span, MergeEnvelopeFt), partner => partner > head, near, sort: false);
            foreach (int partner in near)
            {
                DimLine right = lines[partner];
                CachedPair cachedPair = GetOrCreatePair(left, right, state.Context, state.Counts);
                if (cachedPair.Reject is { } reject)
                {
                    if (collectStays)
                    {
                        state.Counts.NoteStay(left.TraceId, right.TraceId, reject);
                    }
                    continue;
                }

                if (recordStats && !state.Counts.Exhaustive)
                {
                    state.Counts.Cheap++;
                }

                DimPairScore pair = CompletePairScore(cachedPair.BasePair, cachedPair.FacesShare, cachedPair.Pair, left, right, state.Supports, includeDetails: collectStays);
                DimLineScore maxLineUpper = DimLineScore.MergeUpperBound(1, cachedPair.MaxOwnWall, 1, cachedPair.MassShare);
                if (!state.Counts.Exhaustive && MergeScoreGate.Evaluate(maxLineUpper, pair, cachedPair.Pair.HasOpposingShift) is { } upperReject)
                {
                    if (recordStats)
                    {
                        state.Counts.Pruned++;
                    }
                    if (collectStays)
                    {
                        state.Counts.NoteStay(left.TraceId, right.TraceId, upperReject.AsUpperBound(DescribePair(left, right)));
                    }
                    continue;
                }

                candidates.Add(new(head, partner, cachedPair, pair, maxLineUpper.Total + pair.Total));
            }
        }

        return candidates;
    }

    private static CachedPair GetOrCreatePair(DimLine left, DimLine right, DimLineContext context, MergeCounts counts)
    {
        var key = (counts.Original(left), counts.Original(right));
        if (!counts.Exhaustive && counts.Pairs.TryGetValue(key, out CachedPair? existing))
        {
            // Geometry and prepared axes survive a score refresh. Parent identity must be current.
            return ReferenceEquals(key.Item1, left) && ReferenceEquals(key.Item2, right)
                ? existing
                : existing with { Pair = MergeFrame.Create(left, right) };
        }

        MergeFrame pair = MergeFrame.Create(left, right);
        CachedPair created;
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            double cos = Math.Min(1, Math.Abs(pair.Frame.Direction.DotProduct(pair.Item.Direction)));
            StayReason why = StayReason.NotParallel((Math.Acos(cos) * 180 / Math.PI).ToString("0.#", CultureInfo.InvariantCulture));
            created = new(default, 0, pair, string.Empty, why, 0, 0, []);
        }
        else if (GetGapRejectionReason(pair, DimensionAnalysis.MaxMergePerpMm(left, right, context.Own)) is { } pairMiss)
        {
            created = new(default, 0, pair, string.Empty, pairMiss, 0, 0, []);
        }
        else
        {
            (DimPairScore basePair, double facesShare) = CalculateBasePairScore(left, right, pair, context.GapWalls);
            bool nested = pair.CoversItem(DimensionThresholds.CollinearGapMm);
            bool merge = !nested && pair.ItemAlongMax > pair.Frame.AlongMin && pair.ItemAlongMin < pair.Frame.AlongMax;
            string kind = nested ? "nest" : merge ? "merge" : "join";
            double massShare = DimLineScore.MassShareBound(UnitManager.FootToWholeMm(CalculateMergedLength(pair)));
            double maxOwnWall = (HasAnyOwnWall(left, context.Own) || HasAnyOwnWall(right, context.Own)) ? 1.0 : 0.0;
            created = new(basePair, facesShare, pair, kind, null, massShare, maxOwnWall, [], RoomMergePair.FindOwnWallRange(pair, context.Own));
        }

        if (!counts.Exhaustive)
        {
            counts.Pairs.Add(key, created);
        }

        return created;
    }

    private static double CalculateMergedLength(MergeFrame pair)
    {
        XYZ direction = VectorHelper.MeanDirection(pair.Frame.Direction, pair.Item.Direction);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, pair.Frame.ShiftNormal);
        (double alongMin, double alongMax, _) = SegmentMergePredicate.ProjectInto(
            direction,
            shiftNormal,
            pair.Frame.Direction,
            pair.Frame.ShiftNormal,
            pair.AlongMin,
            pair.AlongMax,
            pair.MidPerpOffset);
        return Math.Max(0, alongMax - alongMin);
    }

    private static bool HasAnyOwnWall(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
        => line.BoundaryRawIds.Any(id => own[id].Any(static wall => !wall.IsAuxiliary))
            || line.DimensionElementIds.Any(id => own[id].Any(static wall => !wall.IsAuxiliary));

    private sealed class ReferencePairComparer : IEqualityComparer<(DimLine Left, DimLine Right)>
    {
        internal static ReferencePairComparer Instance { get; } = new();

        public bool Equals((DimLine Left, DimLine Right) x, (DimLine Left, DimLine Right) y)
            => ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right);

        public int GetHashCode((DimLine Left, DimLine Right) obj)
            => unchecked((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Left) * 397)
                ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Right));
    }

    // Distance (feet) from an axis to the nearest dimension line ahead, capped at the clearance limit, and that line's TraceId (0 = none).
    private readonly record struct FrontLine(double Distance, int TraceId);

    private readonly record struct AxisAttempt(JoinOption? Option, RoomLineCornerJoin.AxisSpan? Axis, StayReason? Why);

    private readonly record struct AxisSpec(double PerpInFrame, string Kind, bool CollectStays, WallRange? Range = null, bool Reverse = false);

    // OwnRange: the own-wall stretch of the pair, read once; EvaluatePlanMergeAxis scans the walls only for an axis outside it.
    private sealed record CachedPair(
        DimPairScore BasePair,
        double FacesShare,
        MergeFrame Pair,
        string Kind,
        StayReason? Reject,
        double MassShare,
        double MaxOwnWall,
        Dictionary<(double Offset, bool Reverse), (DimLineScore Upper, DimLineCrowding.PreparedLine Prepared)> PreparedAxes,
        WallRange? OwnRange = null);

    private sealed class MergeCounts(bool exhaustive)
    {
        // A score-only copy has the same geometry and insertion rank as its original.
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DimLine, DimLine> _originals = new();

        internal DimLine Original(DimLine line) => _originals.TryGetValue(line, out DimLine? original) ? original : line;

        internal void TrackRefresh(List<DimLine> before, List<DimLine> after)
        {
            for (int i = 0; i < before.Count; i++)
            {
                if (!ReferenceEquals(before[i], after[i]))
                {
                    _originals.Add(after[i], Original(before[i]));
                }
            }
        }

        internal bool Exhaustive { get; } = exhaustive;
        internal int Cheap { get; set; }
        internal int Full { get; set; }
        internal int Reused { get; set; }
        internal int Pruned { get; set; }
        internal Dictionary<(DimLine Left, DimLine Right), CachedPair> Pairs { get; } = new(ReferencePairComparer.Instance);
        internal List<(int First, int Second, StayReason Why)> Stays { get; } = [];

        private readonly HashSet<(int First, int Second, StayReason Why)> _stayKeys = [];

        internal void StartPass()
        {
            Stays.Clear();
            _stayKeys.Clear();
        }

        internal void NoteStay(int first, int second, StayReason why)
        {
            if (!why.CanMerge)
            {
                return;
            }

            if (_stayKeys.Add((first, second, why)))
            {
                Stays.Add((first, second, why));
            }
        }
    }

    // Only the last pass survives the loop, so log its refusals once and summarize the outcome per line.
    private static void LogFinalStays(List<DimLine> lines, MergeCounts counts)
    {
        // Plain perp/along threshold misses differ only in pair and value: one count per limit, pairs are in the line rows below.
        var thresholdStays = new Dictionary<string, int>();
        foreach ((int first, int second, StayReason why) in counts.Stays)
        {
            if (why.ThresholdKey is { } code)
            {
                thresholdStays[code] = thresholdStays.TryGetValue(code, out int seen) ? seen + 1 : 1;
                continue;
            }

            DimLineJournal.LogStageMessage(
                DimLineStyles.CrossMerge, "#" + first + "+#" + second + " stay " + why.Text);
        }

        foreach (KeyValuePair<string, int> stay in thresholdStays
            .OrderByDescending(static pair => pair.Value)
            .ThenBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge, "stay " + stay.Key + " x" + stay.Value);
        }

        var tallies = new Dictionary<int, Dictionary<string, StayTally>>();
        foreach ((int first, int second, StayReason why) in counts.Stays)
        {
            AddStayTally(tallies, first, why);
            AddStayTally(tallies, second, why);
        }

        foreach (DimLine line in lines)
        {
            string stay = tallies.TryGetValue(line.TraceId, out Dictionary<string, StayTally>? reasons)
                ? FormatStay(reasons)
                : "0: no pairs";
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                "#" + line.TraceId + " stay " + stay + " "
                + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset));
        }
    }

    // Nearest miss per reason, so one row answers why a line stayed and by how much.
    private static void AddStayTally(Dictionary<int, Dictionary<string, StayTally>> tallies, int trace, StayReason why)
    {
        if (!tallies.TryGetValue(trace, out Dictionary<string, StayTally>? reasons))
        {
            reasons = [];
            tallies[trace] = reasons;
        }

        string code = why.Code;
        reasons[code] = reasons.TryGetValue(code, out StayTally seen)
            ? seen.Miss <= why.Miss
                ? seen with { Count = seen.Count + 1 }
                : new StayTally(seen.Count + 1, why.Detail, why.Miss)
            : new StayTally(1, why.Detail, why.Miss);
    }

    private static string FormatStay(Dictionary<string, StayTally> reasons)
        => reasons.Values.Sum(static tally => tally.Count) + ": " + string.Join(", ", reasons
            .OrderByDescending(static pair => pair.Value.Count)
            .ThenBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => pair.Key + " " + pair.Value.Count
                + (pair.Value.Detail.Length == 0 ? string.Empty : " (" + pair.Value.Detail + ")")));

    private readonly record struct StayTally(int Count, string Detail, double Miss);

    private readonly record struct MergeCandidate(int Head, int Partner, CachedPair Cached, DimPairScore Pair, double UpperBound);

    // Inputs behind the pair factors (overlap, perp offset, rooms), so a refusal is readable without the other log sections.
    private static string DescribePair(DimLine first, DimLine second)
        => " | " + DescribeLine(first) + " ; " + DescribeLine(second);

    private static string DescribeLine(DimLine line)
        => "#" + line.TraceId + " rooms=" + DimLineSnapshots.FormatRoomIds(line) + " "
            + DimLineLogText.FormatGeometry(line.Direction, line.ShiftNormal, line.AlongMin, line.AlongMax, line.PerpOffset);

    internal readonly record struct JoinOption(
        int Head,
        int Partner,
        int MinTraceId,
        int MaxTraceId,
        DimLine Line,
        string Kind,
        DimPairScore Pair,
        double BestParentScore = 0,
        double BestParentAxisDistance = 0,
        string? Rung = null,
        Func<string>? Misses = null,
        double FrameOffset = 0,
        WallRange? Range = null)
    {
        internal List<JoinOption>? FollowUps { get; init; }

        public DimLineScore Score => Line.Score!.Value;

        public double Total => Score.Total + Pair.Total;
    }

    // Winner = largest line + pair score. Options within DimLineScoreTieShare of it are equal: options within the same tie band of BestParentScore first prefer the axis of the better parent line, then higher BestParentScore, shift normal, lowest result geometry, and smallest parent TraceIds.
    internal static JoinOption? SelectBestMerge(List<JoinOption> options)
    {
        List<JoinOption> tied = BestByTotal(options, static option => option.Total);
        if (tied.Count == 0)
        {
            return null;
        }

        List<JoinOption> bestParents = BestByTotal(tied, static option => option.BestParentScore);
        JoinOption best = bestParents[0];
        for (int i = 1; i < bestParents.Count; i++)
        {
            if (CompareTiedOptions(bestParents[i], best) < 0)
            {
                best = bestParents[i];
            }
        }

        return best;
    }

    private static int CompareTiedOptions(JoinOption left, JoinOption right)
    {
        int c = left.BestParentAxisDistance.CompareTo(right.BestParentAxisDistance);
        if (c != 0)
        {
            return c;
        }

        c = right.BestParentScore.CompareTo(left.BestParentScore);
        if (c != 0)
        {
            return c;
        }

        c = right.Line.ShiftScore.CompareTo(left.Line.ShiftScore);
        if (c != 0)
        {
            return c;
        }

        c = left.Line.PerpOffset.CompareTo(right.Line.PerpOffset);
        if (c != 0)
        {
            return c;
        }

        c = left.Line.AlongMin.CompareTo(right.Line.AlongMin);
        if (c != 0)
        {
            return c;
        }

        c = left.Line.AlongMax.CompareTo(right.Line.AlongMax);
        if (c != 0)
        {
            return c;
        }

        c = left.MinTraceId.CompareTo(right.MinTraceId);
        return c != 0 ? c : left.MaxTraceId.CompareTo(right.MaxTraceId);
    }

    private static readonly IComparer<DimLine> LineScoreComparer = Comparer<DimLine>.Create(CompareLinesByScoreDescending);

    private static int CompareLinesByScoreDescending(DimLine left, DimLine right)
    {
        int byScore = right.Score!.Value.Total.CompareTo(left.Score!.Value.Total);
        if (byScore != 0)
        {
            return byScore;
        }

        int byShift = right.ShiftScore.CompareTo(left.ShiftScore);
        if (byShift != 0)
        {
            return byShift;
        }

        int byLength = right.Length.CompareTo(left.Length);
        if (byLength != 0)
        {
            return byLength;
        }

        int byPerp = left.PerpOffset.CompareTo(right.PerpOffset);
        if (byPerp != 0)
        {
            return byPerp;
        }

        int byAlongMin = left.AlongMin.CompareTo(right.AlongMin);
        if (byAlongMin != 0)
        {
            return byAlongMin;
        }

        int byAlongMax = left.AlongMax.CompareTo(right.AlongMax);
        if (byAlongMax != 0)
        {
            return byAlongMax;
        }

        return left.TraceId.CompareTo(right.TraceId);
    }

    internal static List<T> BestByTotal<T>(IReadOnlyList<T> items, Func<T, double> total)
    {
        if (items.Count == 0)
        {
            return [];
        }

        double best = items.Max(total);
        return [.. items.Where(item => best - total(item) < DimensionThresholds.DimLineScoreTieShare || total(item) == best)];
    }

    internal static bool TryCompleteAxis(DimLine first, DimLine[] neighbours,
        Func<DimLine, DimLine, DimLine[], DimLine?> tryJoin, out IReadOnlyList<(DimLine Other, DimLine Joined)> steps)
        => TryCompleteAxis(first, neighbours, tryJoin, static line => line, out steps);

    // Keep the plan (including DimStep.Dimensions face selections) private until the entire span is clear.
    internal static bool TryCompleteAxis<T>(DimLine first, DimLine[] neighbours,
        Func<DimLine, DimLine, DimLine[], T?> tryJoin, Func<T, DimLine> lineOf,
        out IReadOnlyList<(DimLine Other, T Joined)> steps) where T : class
    {
        steps = [];
        List<(DimLine, T)>? pending = null;
        DimLine current = first;
        int i = 0;
        bool blocked = false;
        while (i < neighbours.Length)
        {
            DimLine other = neighbours[i++];
            if (other.Weight == BoundaryWeight.Invisible || !OverlapsAxis(current.Span, other))
            {
                continue;
            }

            var remaining = new DimLine[neighbours.Length - 1];
            Array.Copy(neighbours, remaining, i - 1);
            Array.Copy(neighbours, i, remaining, i - 1, neighbours.Length - i);
            if (tryJoin(current, other, remaining) is not T step || !OverlapsAxis(first.Span, lineOf(step)))
            {
                blocked = true;
                continue;
            }

            (pending ??= []).Add((other, step));
            current = lineOf(step);
            neighbours = remaining;
            // A longer line may now reach a previous neighbour or allow a rejected pair.
            i = 0;
            blocked = false;
        }

        if (!blocked && pending is not null)
        {
            steps = pending;
        }

        return !blocked;
    }

    private static List<DimLine> MergeFixedPoint(
        IReadOnlyList<DimLine> rawLines,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom,
        Func<DimLine, bool>? occupiedOutsideRoom)
    {
        var lines = new List<DimLine>(rawLines);
        double padFt = UnitManager.MmToFoot(Math.Max(alongGapMm, perpMm) + 1);
        int count = lines.Count;
        bool[] alive = [.. Enumerable.Repeat(true, count)];
        var near = new List<int>();
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            var index = new PlanXyIndex(padFt);
            for (int i = 0; i < count; i++)
            {
                if (alive[i])
                {
                    index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, padFt));
                }
            }

            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (FindMergePartner(index, idx, last, out int other) is DimLine merged)
                {
                    lines[idx] = merged;
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        var active = new List<DimLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            if (alive[i])
            {
                active.Add(lines[i]);
            }
        }

        return active;

        DimLine? FindMergePartner(PlanXyIndex index, int idx, int last, out int other)
        {
            CollectNearbyCandidates(index, RoomLineCornerJoin.CreatePaddedBounds(lines[idx].Span, padFt), candidate => candidate > idx && alive[candidate], near);
            foreach (int candidate in near)
            {
                if (candidate > last && alive[candidate]
                    && TryMergeInside(lines[idx], lines[candidate], context, alongGapMm, perpMm, smallRoom,
                        () => [.. lines.Where((_, k) => k != idx && k != candidate && alive[k])]) is DimLine result)
                {
                    IReadOnlyList<(DimLine Other, DimLine Joined)> steps = [];
                    if (smallRoom)
                    {
                        DimLine[] neighbours = [.. lines.Where((_, k) => k != idx && k != candidate && alive[k])];
                        if (!TryCompleteAxis(result, neighbours, (joined, next, rest) =>
                            TryMergeInside(joined, next, context, alongGapMm, perpMm, true, () => rest), out steps)
                            || occupiedOutsideRoom?.Invoke(steps.Count == 0 ? result : steps[^1].Joined) == true)
                        {
                            continue;
                        }
                    }

                    result = result with { TraceId = context.TraceIds.Allocate(lines[idx].TraceId, lines[candidate].TraceId) };
                    if (steps.Count > 0)
                    {
                        foreach (var step in steps)
                        {
                            int taken = lines.FindIndex(line => ReferenceEquals(line, step.Other));
                            alive[taken] = false;
                            result = step.Joined with { TraceId = context.TraceIds.Allocate(result.TraceId, step.Other.TraceId) };
                        }
                    }

                    other = candidate;
                    return result;
                }
            }

            other = 0;
            return null;
        }
    }

    private static void CollectNearbyCandidates(PlanXyIndex index, XyBox box, Func<int, bool> keep, List<int> into, bool sort = true)
    {
        into.Clear();
        index.Visit(box, candidate =>
        {
            if (keep(candidate))
            {
                into.Add(candidate);
            }
        });
        if (sort)
        {
            into.Sort();
        }
    }

    private static (List<DimLine> Visible, List<DimLine> Invisible) SeparateInvisible(IReadOnlyList<DimLine> lines)
    {
        ILookup<bool, DimLine> byHidden = lines.ToLookup(static line => line.Weight == BoundaryWeight.Invisible);
        return ([.. byHidden[false]], [.. byHidden[true]]);
    }


    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom,
        Func<DimLine[]> collectNeighbours)
    {
        IReadOnlyList<PlanWallAxes.Axis> walls = context.GapWalls;
        MergeFrame pair = MergeFrame.Create(left, right);
        bool perpOk = smallRoom ? pair.AreParallelWithinGap(perpMm) : pair.HaveSameShiftWithinGap(perpMm);
        if (!perpOk || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(alongGapMm)))
        {
            return null;
        }

        if (smallRoom)
        {
            int priority = RoomMergePair.CompareSmallRoomPriority(pair.Frame, pair.Item);
            bool distinctAxes = Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance;
            if (priority == 0 && (distinctAxes || pair.AlongOverlap > 0))
            {
                return null;
            }

            if (priority > 0)
            {
                (double min, double max, double perp) = pair.Frame.ProjectInto(pair.Item);
                pair = new MergeFrame(pair.Item, pair.Frame, min, max, perp);
            }

            RoomLineCornerJoin.AxisSpan winnerAxis = pair.CreateSpanAtOffset(pair.Frame.PerpOffset);
            RoomLineCornerJoin.AxisSpan oriented = pair.Frame.HasOpposingShift(pair.Item)
                ? ChooseSmallRoomNormal(pair, winnerAxis, context.GapObstacles, collectNeighbours()) : winnerAxis;
            int normalSign = winnerAxis.ShiftNormal.DotProduct(oriented.ShiftNormal) < 0 ? -1 : 1;
            if (RoomMergePair.GetAxisRejectionReason(pair, winnerAxis, walls, context.Own, normalSign, logSection: DimLineStyles.SmallRoom) is not null)
            {
                return null;
            }

            DimLine merged = BuildPlanLine(pair, oriented, walls, preserveAxis: true);
            DimLine scored = context.PrepareAndScoreLine(merged);
            return GetMeasuredSegmentRejection(scored, context.Own) is null ? scored : null;
        }

        RoomLineCornerJoin.AxisSpan preferred = pair.CreateSpanAtOffset(pair.AxisPerp);
        (RoomLineCornerJoin.AxisSpan? walled, bool shifted, _) = RoomMergePair.ChooseWallConstrainedAxis(
            pair, preferred, walls);
        if (walled is not RoomLineCornerJoin.AxisSpan chosen)
        {
            return null;
        }

        RoomLineCornerJoin.AxisSpan axis = shifted
            ? ChoosePlanMergeAxis(pair, chosen, context.GapObstacles, collectNeighbours(), preferred.PerpOffset) : chosen;
        if (axis.ShiftNormal.DotProduct(chosen.ShiftNormal) < 0
            && RoomMergePair.GetAxisRejectionReason(pair, chosen, walls, own: null, normalSign: -1) is not null)
        {
            return null;
        }

        return BuildPlanLine(pair, axis, walls);
    }

}
