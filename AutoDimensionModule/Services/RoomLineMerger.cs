using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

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
        bool smallRoom = false)
    {
        (List<DimLine> visibleLines, List<DimLine> invisibleLines) = SeparateInvisible(roomLines);
        List<DimLine> localMerged = MergeFixedPoint(
            visibleLines,
            context.TraceIds,
            UnitManager.MmToFoot(Math.Max(alongGapMm, perpMm) + 1),
            (left, right) => TryMergeInside(left, right, context, alongGapMm, perpMm, smallRoom));
        localMerged.AddRange(invisibleLines);
        return localMerged;
    }

    public static List<DimLine> MergeAcrossRooms(IReadOnlyList<DimLine> rawLines, DimLineContext context)
        => MergeAcrossRoomsCore(rawLines, context, exhaustive: false);

    internal static DimLine? BuildFinalCollinearLine(DimLine left, DimLine right, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        MergeFrame pair = MergeFrame.Create(left, right);
        if (!pair.HaveSameShiftWithinGap(DimensionThresholds.MergeMaxPerpMm)
            || !pair.AreAlongRangesConnected(UnitManager.MmToFoot(300))
            || PlanWallAxes.CalculateWallSeparationScore(pair.Frame.Span, pair.ItemSpan, walls) < 1)
        {
            return null;
        }

        return WithPerimeterWallAxes(BuildMergedLine(pair, axis), walls);
    }

    // Checks shared by every merge of two chains into one: the joined line still resolves faces, keeps them apart and keeps the parents' measurements.
    internal static (ChainFact? Fact, string? Why) GetJoinRejection(DimensionRunContext context, DimLine joined, PreparedDimensionReferences references, ChainFact[] parents)
    {
        if (DimensionChainRequests.CreateRetainedChainFact(context, joined, references) is not ChainFact fact)
        {
            return (null, "short geometry");
        }

        if (DimensionAnalysis.HasNearWitnesses(fact, DimensionThresholds.FacePickMm))
        {
            return (null, "faces closer than FacePickMm");
        }

        return PreservesFinalMeasurements(parents, fact)
            ? (fact, null)
            : (null, "required aggregate or segment would disappear");
    }

    internal static bool PreservesFinalMeasurements(ChainFact[] parents, ChainFact joined)
    {
        HashSet<PlanMeasure> required = PlanCoverage.CollectMeasuredPairs(parents);
        HashSet<PlanMeasure> actual = PlanCoverage.CollectMeasuredPairs([joined]);
        return PlanCoverage.FindLostMeasures(required, actual).Length == 0;
    }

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
        var counts = new MergeCounts(exhaustive);
        while (FindBestMerge(lines, context, counts) is JoinOption best)
        {
            DimLine left = lines[best.Head];
            DimLine right = lines[best.Partner];
            DimLine merged = best.Line with { TraceId = context.TraceIds.Allocate(left.TraceId, right.TraceId) };
            DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
                "#" + left.TraceId + "+#" + right.TraceId + "→#" + merged.TraceId + " " + best.Kind
                + " score " + DimLineScore.FormatValue(best.Total) + " (line " + DimLineScore.FormatValue(best.Score.Total) + " + pair " + DimLineScore.FormatValue(best.Pair.Total) + ")"
                + DescribeSideChoice(left, right, best.Line, lines, context)
                + DescribeAxisChoice(left, right, best.Line, best.Rung)
                + (best.Misses?.Invoke() is { Length: > 0 } misses ? " rejected: " + misses : string.Empty));
            lines.RemoveAt(best.Partner);
            lines.RemoveAt(best.Head);
            InsertSorted(lines, merged);
            // Common and crossings can change globally. Reopen even previously pruned pairs.
        }

        DimLineJournal.LogStageMessage(DimLineStyles.CrossMerge,
            $"Merge evaluations: cheap {counts.Cheap}, full {counts.Full}, reused {counts.Reused}, proven pruned {counts.Pruned}; source full {visible.Count}");
        LogFinalStays(lines, counts);
        return
        [
            // Candidate scores were measured against intermediate line sets; final lines are rescored in full against the final set.
            .. context.RefreshCrowding([.. lines.Select(context.RecalculateScore)]),
            .. invisible.Select(context.WithWallAxisGap),
        ];
    }

    private static List<DimLine> ScoreInitialLines(IReadOnlyList<DimLine> visible, DimLineContext context)
    {
        // Merged candidates re-measure crowding and crossings against the current set; source lines start with the full set.
        List<DimLine> lines = context.RefreshCrowding([.. visible.Select(context.PrepareAndScoreLine)]);
        lines.Sort(LineScoreComparer);
        return lines;
    }

    private sealed class MergePassState(List<DimLine> lines, DimLineContext context, MergeCounts counts)
    {
        internal List<DimLine> Lines { get; } = lines;
        internal DimLineContext Context { get; } = context;
        internal MergeCounts Counts { get; } = counts;
        internal PlanXyIndex Index { get; } = new(MergeEnvelopeFt);
        internal SupportUsage Supports { get; } = new();
        internal List<DimLine> Neighbours { get; } = [];
        internal List<PlanWallAxes.Axis> OpposingObstacles { get; } = [];
    }

    // Accept the current axis without trying the next step when its line score is within one point of DimLineScore.Ceiling.
    private const double SufficientMergeScore = DimLineScore.Ceiling - 1;

    private static JoinOption? FindBestMerge(List<DimLine> lines, DimLineContext context, MergeCounts counts)
    {
        var state = new MergePassState(lines, context, counts);
        for (int i = 0; i < lines.Count; i++)
        {
            state.Index.Add(i, RoomLineCornerJoin.CreatePaddedBounds(lines[i].Span, MergeEnvelopeFt));
            state.Supports.Add(lines[i]);
        }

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

        return SelectBestMerge(options);
    }

    private static void CollectFinalStays(MergePassState state)
    {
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

        // The shift normal is chosen once on the midpoint axis; the parent probe and the shift reuse it, so every score is measured on one valid normal.
        XYZ shiftNormal = ChoosePlanMergeAxis(pair, pair.MidPerpOffset, left, right, state.Context, left.HasOpposingShift(right) ? OtherLines(state, candidate) : null).ShiftNormal;

        // Steps 1-2: midpoint axis; keep immediately if its line score is near the ceiling and no dimension line is close ahead.
        double frontLimit = UnitManager.MmToFoot(DimensionThresholds.MergeFrontLineClearanceMm);
        AxisAttempt mid = EvaluateAxis(state, candidate, bestParent, new(pair.MidPerpOffset, shiftNormal, cached.Kind, collectStays));
        FrontLine midFront = FrontClearance(state, candidate, mid.Axis, frontLimit);
        if (mid.Option is { } midOption && midOption.Score.Total >= SufficientMergeScore && midFront.Distance >= frontLimit)
        {
            rejectWhy = null;
            return midOption with { Rung = DescribeRung("mid", DescribeAxisScore(midOption, midFront, frontLimit), "not tried", "not tried") };
        }

        // Steps 3-4: higher-scoring parent's axis; same early exit.
        bool sameAsMid = Math.Abs(bestParentPerp - pair.MidPerpOffset) <= SegmentMergePredicate.AlmostEqualTolerance;
        AxisAttempt parent = sameAsMid
            ? mid
            : EvaluateAxis(state, candidate, bestParent, new(bestParentPerp, shiftNormal, cached.Kind, collectStays));
        FrontLine parentFront = sameAsMid ? midFront : FrontClearance(state, candidate, parent.Axis, frontLimit);
        if (!sameAsMid && parent.Option is { } parentOption && parentOption.Score.Total >= SufficientMergeScore && parentFront.Distance >= frontLimit)
        {
            rejectWhy = null;
            return parentOption with { Rung = DescribeRung("parent", DescribeAxisScore(mid.Option, midFront, frontLimit), DescribeAxisScore(parentOption, parentFront, frontLimit), "not tried") };
        }

        // Neither axis is good enough on its own: also try the other parent's axis, then compare all of them and the step-5 shift.
        double otherPerp = ReferenceEquals(bestParent, pair.Frame) ? pair.ItemPerpOffset : pair.Frame.PerpOffset;
        bool otherTried = Math.Abs(otherPerp - pair.MidPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance
            && Math.Abs(otherPerp - bestParentPerp) > SegmentMergePredicate.AlmostEqualTolerance;
        AxisAttempt other = otherTried
            ? EvaluateAxis(state, candidate, bestParent, new(otherPerp, shiftNormal, cached.Kind, collectStays))
            : default;
        FrontLine otherFront = otherTried ? FrontClearance(state, candidate, other.Axis, frontLimit) : new(frontLimit, 0);
        // The journal shows which axis won and what each axis scored (gate score; "!" and the distance in mm when a dimension line ahead blocks it).
        string Rung(string rung) => DescribeRung(rung,
            DescribeAxisScore(mid.Option, midFront, frontLimit),
            sameAsMid ? "=mid" : DescribeAxisScore(parent.Option, parentFront, frontLimit),
            otherTried ? DescribeAxisScore(other.Option, otherFront, frontLimit) : "=other");

        // Why the axes that failed did so; re-evaluated lazily, only for the merge the journal prints.
        string Misses()
        {
            var parts = new List<string>();
            void Note(string name, AxisAttempt attempt, double perp)
            {
                if (attempt.Option is null)
                {
                    parts.Add(name + " " + DescribeMiss(EvaluateAxis(state, candidate, bestParent, new(perp, shiftNormal, cached.Kind, true)).Why));
                }
            }

            Note("mid", mid, pair.MidPerpOffset);
            if (!sameAsMid)
            {
                Note("parent", parent, bestParentPerp);
            }

            if (otherTried)
            {
                Note("other", other, otherPerp);
            }

            return string.Join("; ", parts);
        }

        // Distance beats score: the clear axes compete on score; with none clear, the ones farthest from the line ahead compete.
        // A tie keeps the midpoint axis unless one parent clearly outscores the other; then the merge stays on a parent's axis.
        AxisAttempt[] axes = [mid, sameAsMid ? default : parent, other];
        double[] clearances = [midFront.Distance, parentFront.Distance, otherFront.Distance];
        double bestClearance = 0;
        for (int i = 0; i < axes.Length; i++)
        {
            if (axes[i].Option is not null)
            {
                bestClearance = Math.Max(bestClearance, clearances[i]);
            }
        }

        bool parentsDiffer = DimLineScore.Compare(left.Score!.Value, right.Score!.Value) != 0;
        int baseIndex = -1;
        for (int i = 0; i < axes.Length; i++)
        {
            if (axes[i].Option is not { } option || clearances[i] < bestClearance - SegmentMergePredicate.AlmostEqualTolerance)
            {
                continue;
            }

            if (baseIndex < 0 || !ReferenceEquals(PickBetterOption(axes[baseIndex].Option, option, preferParentOnTie: parentsDiffer)?.Line, axes[baseIndex].Option?.Line))
            {
                baseIndex = i;
            }
        }

        JoinOption? baseline = baseIndex >= 0 ? axes[baseIndex].Option : null;
        bool baselineClear = baseIndex >= 0 && clearances[baseIndex] >= frontLimit;

        // Step 5: shift along the shift normal by 100..500 mm from the stronger wall-valid baseline axis based on Gap distance.
        RoomLineCornerJoin.AxisSpan? stepBase = baseIndex >= 0 ? axes[baseIndex].Axis : (parent.Axis ?? mid.Axis);

        AxisAttempt shifted = default;
        if (stepBase is RoomLineCornerJoin.AxisSpan baseAxis)
        {
            int stepMm = MeasureObstacleStepMm(baseAxis, state, candidate);
            if (stepMm > 0)
            {
                RoomLineCornerJoin.AxisSpan shiftedAxis = baseAxis with { PerpOffset = baseAxis.PerpOffset + UnitManager.MmToFoot(stepMm) };
                double shiftedPerp = shiftedAxis.ShiftNormal.DotProduct(pair.Frame.ShiftNormal) < 0
                    ? -shiftedAxis.PerpOffset
                    : shiftedAxis.PerpOffset;
                shifted = EvaluateAxis(state, candidate, bestParent, new(shiftedPerp, baseAxis.ShiftNormal, cached.Kind + " shift", collectStays));
                // The shift moves toward the front: it needs a clear axis, and then beats a blocked baseline or a lower total.
                if (shifted.Option is { } shiftedOption
                    && FrontClearance(state, candidate, shifted.Axis, frontLimit).Distance >= frontLimit
                    && (baseline is not { } baseOption || !baselineClear || shiftedOption.Total > baseOption.Total))
                {
                    rejectWhy = null;
                    return shiftedOption with { Rung = Rung("shift"), Misses = Misses };
                }
            }
        }

        if (baseline is not null)
        {
            rejectWhy = null;
            return baseline.Value with { Rung = Rung("baseline"), Misses = Misses };
        }

        StayReason? wallFallbackWhy = null;
        if (mid.Axis is null && parent.Axis is null)
        {
            JoinOption? wallFallback = TryEvaluateWallShiftFallback(state, candidate, bestParent, collectStays, out wallFallbackWhy);
            if (wallFallback is not null)
            {
                rejectWhy = null;
                return wallFallback;
            }
        }

        rejectWhy = collectStays ? CombineRejections(mid.Why, sameAsMid ? null : parent.Why, shifted.Why, wallFallbackWhy) : null;
        return null;
    }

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
                AxisAttempt attempt = EvaluateAxis(state, candidate, bestParent, new(axis.PerpOffset, null, candidate.Cached.Kind + " shift", collectStays));
                if (attempt.Option is { } option)
                {
                    best = PickBetterOption(best, option);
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

    // first is the midpoint option and second the parent-axis option (wall fallback: best so far vs the new option);
    // on an exact total tie preferParentOnTie hands the win to the parent axis when it wins CompareTiedOptions.
    private static JoinOption? PickBetterOption(JoinOption? first, JoinOption? second, bool preferParentOnTie = false)
    {
        if (first is not { } left)
        {
            return second;
        }

        if (second is not { } right)
        {
            return left;
        }

        if (Math.Abs(left.Total - right.Total) > 1e-9)
        {
            return left.Total > right.Total ? left : right;
        }

        // The midpoint axis is evaluated first, so on a tie without a clear better parent it keeps the line where it is.
        return preferParentOnTie && CompareTiedOptions(left, right) > 0 ? right : left;
    }

    private static StayReason? CombineRejections(StayReason? first, StayReason? second, StayReason? third, StayReason? fourth)
    {
        StayReason? combined = first;
        foreach (StayReason? part in (ReadOnlySpan<StayReason?>)[second, third, fourth])
        {
            if (part is not null)
            {
                combined = StayReason.Append(combined, part, "; ");
            }
        }

        return combined;
    }

    private static AxisAttempt EvaluateAxis(MergePassState state, MergeCandidate candidate, DimLine bestParent, AxisSpec spec)
    {
        CachedPair cached = candidate.Cached;
        MergeFrame pair = cached.Pair;
        RoomLineCornerJoin.AxisSpan frameAxis = pair.CreateSpanAtOffset(spec.PerpInFrame);
        int normalSign = spec.FixedNormal is XYZ intended && frameAxis.ShiftNormal.DotProduct(intended) < 0 ? -1 : 1;
        if ((RoomMergePair.GetAxisRejectionReason(pair, frameAxis, state.Context.GapWalls, state.Context.Own, normalSign)
                ?? RoomMergePair.GetColumnRejectionReason(pair, frameAxis, state.Context.ColumnCenters, normalSign)) is string axisMiss)
        {
            StayReason? why = spec.CollectStays ? StayReason.Axis(DimLineLogText.FormatFeetAsWholeMm(spec.PerpInFrame), axisMiss) : null;
            return new(null, null, why);
        }

        DimLine left = state.Lines[candidate.Head];
        DimLine right = state.Lines[candidate.Partner];
        RoomLineCornerJoin.AxisSpan chosenAxis = spec.FixedNormal is XYZ normal
            ? (frameAxis.ShiftNormal.DotProduct(normal) < 0 ? frameAxis.Reversed : frameAxis)
            : ChoosePlanMergeAxis(pair, spec.PerpInFrame, left, right, state.Context, left.HasOpposingShift(right) ? OtherLines(state, candidate) : null);

        DimLine built = WithPerimeterWallAxes(BuildMergedLine(pair, chosenAxis), state.Context.GapWalls);
        if (!state.Counts.Exhaustive)
        {
            DimLineScore upper = state.Context.CalculateMergeScoreUpperBound(built);
            if (IsScoreRejected(upper, candidate.Pair))
            {
                StayReason? upperWhy = spec.CollectStays
                    ? ScoreRejection(upper, candidate.Pair)!.AsUpperBound(DescribePair(left, right))
                    : null;
                return new(null, chosenAxis, upperWhy);
            }
        }

        DimLineCrowding.PreparedLine prepared = GetOrScoreMergedLine(state, cached, built, spec);
        // Square obstacles are framed at DimLineCrowding.ObstaclePadFt (DimLineCrowding.BuildSquareObstacles); neighbour lines need the same frame,
        // or the depth-rectangle part of Crowding misses far parallel lines that the final rescoring sees.
        CollectNeighbours(state, RoomLineCornerJoin.CreatePaddedBounds(built.Span, DimLineCrowding.ObstaclePadFt(built.Length)), candidate.Head, candidate.Partner);
        DimLine joined = DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, state.Neighbours);
        if (IsScoreRejected(joined.Score!.Value, candidate.Pair))
        {
            StayReason? scoreWhy = spec.CollectStays ? ScoreRejection(joined.Score!.Value, candidate.Pair) : null;
            return new(null, chosenAxis, scoreWhy);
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
            Math.Round(UnitManager.FootToMm(axisOffsetFt), 3));
        return new(option, chosenAxis, null);
    }

    private static DimLineCrowding.PreparedLine GetOrScoreMergedLine(MergePassState state, CachedPair cached, DimLine built, AxisSpec spec)
    {
        long perpKey = (long)Math.Round(UnitManager.FootToMm(spec.PerpInFrame) * 1000);
        int normalSign = built.ShiftNormal.DotProduct(cached.Pair.Frame.ShiftNormal) < 0 ? -1 : 1;
        var key = (perpKey, normalSign);
        if (!state.Counts.Exhaustive && cached.PreparedAxes.TryGetValue(key, out DimLineCrowding.PreparedLine cachedAxis))
        {
            if (!spec.CollectStays)
            {
                state.Counts.Reused++;
            }
            return cachedAxis;
        }

        if (!spec.CollectStays)
        {
            state.Counts.Full++;
        }
        // Measured coefficients do not depend on the line set and survive in the cache; crowding and crossings are re-measured per evaluation.
        DimLine scored = state.Context.PrepareAndScoreLine(built);
        DimLineCrowding.PreparedLine prepared = DimLineCrowding.Prepare(scored, state.Context.GapObstacles);
        if (!state.Counts.Exhaustive)
        {
            cached.PreparedAxes.Add(key, prepared);
        }
        return prepared;
    }

    // Opposing parents use gap and crowding first, then the direction toward the building center.
    internal static RoomLineCornerJoin.AxisSpan ChoosePlanMergeAxis(MergeFrame pair, double perpOffset, DimLine left, DimLine right, DimLineContext context, IReadOnlyList<DimLine>? neighbours = null)
    {
        RoomLineCornerJoin.AxisSpan baseAxis = pair.CreateSpanAtOffset(perpOffset);
        if (left.ShiftNormal.DotProduct(right.ShiftNormal) >= 0)
        {
            return baseAxis.ShiftNormal.DotProduct(left.ShiftNormal) < 0 ? baseAxis.Reversed : baseAxis;
        }

        double forwardMean = MeanSideValue(pair, baseAxis, context, neighbours);
        double reverseMean = MeanSideValue(pair, baseAxis.Reversed, context, neighbours);
        if (Math.Abs(reverseMean - forwardMean) > 1e-9)
        {
            return reverseMean > forwardMean ? baseAxis.Reversed : baseAxis;
        }

        XYZ? center = right.FindLargestRoomWithCenter(left.FindLargestRoomWithCenter())?.DirectionCenter ?? context.BuildingCenter;
        return DimLine.ShiftDirectionScore(center, baseAxis.ShiftNormal, baseAxis.PerpOffset) < 0
            ? baseAxis.Reversed : baseAxis;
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

    // Log tail of a merge: parent and result shift normals; for opposing parents also the mean (gap, rectangle depth) in mm of both sides.
    private static string DescribeSideChoice(DimLine left, DimLine right, DimLine merged, List<DimLine> lines, DimLineContext context)
    {
        string text = $" n[{FormatNormal(left)} {FormatNormal(right)} -> {FormatNormal(merged)}]";
        if (!left.HasOpposingShift(right))
        {
            return text;
        }

        MergeFrame pair = MergeFrame.Create(left, right);
        RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(merged.ProjectInto(pair.Frame).PerpOffset);
        var others = lines.Where(line => line.TraceId != left.TraceId && line.TraceId != right.TraceId).ToList();
        double forward = MeanSideValue(pair, axis, context, others);
        double reverse = MeanSideValue(pair, axis.Reversed, context, others);
        return text + $" side-mean-mm {FormatNormal(axis.ShiftNormal)}={forward.ToString("0")} {FormatNormal(axis.Reversed.ShiftNormal)}={reverse.ToString("0")}";
    }

    private static string FormatNormal(DimLine line) => FormatNormal(line.ShiftNormal);

    private static string FormatNormal(XYZ normal) => $"{normal.X:0.##},{normal.Y:0.##}";

    // Both terms are lengths in mm, capped at MaxDepthMm: the wall gap, and the intersection area of the depth rectangles as the depth of a 1 m wide strip.
    private static double MeanSideValue(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, DimLineContext context, IReadOnlyList<DimLine>? neighbours)
    {
        double gapMm = Math.Min(context.MeasureGapMm(axis), DimLineCrowding.MaxDepthMm);
        if (neighbours is null)
        {
            return gapMm;
        }

        double depthMm = DimLineCrowding.MeasureRectangleDepthMm(BuildMergedLine(pair, axis), neighbours, context.GapObstacles);
        return (gapMm + depthMm) / 2;
    }

    private static List<DimLine> OtherLines(MergePassState state, MergeCandidate candidate)
    {
        var others = new List<DimLine>(state.Lines.Count);
        for (int k = 0; k < state.Lines.Count; k++)
        {
            if (k != candidate.Head && k != candidate.Partner)
            {
                others.Add(state.Lines[k]);
            }
        }

        return others;
    }

    private static int MeasureObstacleStepMm(RoomLineCornerJoin.AxisSpan axis, MergePassState state, MergeCandidate candidate)
    {
        List<PlanWallAxes.Axis> opposingLines = state.OpposingObstacles;
        opposingLines.Clear();
        for (int k = 0; k < state.Lines.Count; k++)
        {
            if (k == candidate.Head || k == candidate.Partner)
            {
                continue;
            }

            DimLine other = state.Lines[k];
            if (VectorHelper.IsParallel(axis.ShiftNormal, other.ShiftNormal) && other.ShiftNormal.DotProduct(axis.ShiftNormal) >= 0)
            {
                continue;
            }

            PlanWallAxes.Axis otherAxis = PlanWallAxes.ToAxis(other);
            if (PlanWallAxes.HasObstacleAhead(axis, otherAxis, crossWalls: true))
            {
                opposingLines.Add(otherAxis);
            }
        }

        int gapMm = opposingLines.Count == 0
            ? state.Context.MeasureGapMm(axis)
            : PlanWallAxes.MeasureScoreGapMm(axis, state.Context.GapObstacles, opposingLines);
        return gapMm switch
        {
            >= 5000 => 500,
            >= 4000 => 400,
            >= 3000 => 300,
            >= 2000 => 200,
            >= 1000 => 100,
            _ => 0,
        };
    }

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

            XYZ start = RoomLineCornerJoin.GetPointAt(other.Span, other.AlongMin);
            XYZ end = RoomLineCornerJoin.GetPointAt(other.Span, other.AlongMax);
            double u1 = start.DotProduct(span.Direction);
            double u2 = end.DotProduct(span.Direction);
            double overlap = Math.Min(span.AlongMax, Math.Max(u1, u2)) - Math.Max(span.AlongMin, Math.Min(u1, u2));
            double ahead = start.DotProduct(span.ShiftNormal) - span.PerpOffset;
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

    private static void CollectNeighbours(MergePassState state, XyBox crossingBounds, int head, int partner)
    {
        state.Neighbours.Clear();
        state.Index.Visit(crossingBounds, k =>
        {
            if (k != head && k != partner)
            {
                state.Neighbours.Add(state.Lines[k]);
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

                DimPairScore pair = CompletePairScore(cachedPair.BasePair, cachedPair.FacesShare, cachedPair.Pair, left, right, state.Supports);
                DimLineScore maxLineUpper = DimLineScore.MergeUpperBound(1, cachedPair.MaxOwnWall, 1, cachedPair.MassShare);
                if (!state.Counts.Exhaustive && IsScoreRejected(maxLineUpper, pair))
                {
                    if (recordStats)
                    {
                        state.Counts.Pruned++;
                    }
                    if (collectStays)
                    {
                        state.Counts.NoteStay(left.TraceId, right.TraceId, ScoreRejection(maxLineUpper, pair)!.AsUpperBound(DescribePair(left, right)));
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
        if (!counts.Exhaustive && counts.Pairs.TryGetValue((left, right), out CachedPair? existing))
        {
            return existing;
        }

        MergeFrame pair = MergeFrame.Create(left, right);
        CachedPair created;
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            double cos = Math.Min(1, Math.Abs(pair.Frame.Direction.DotProduct(pair.Item.Direction)));
            StayReason why = StayReason.NotParallel((Math.Acos(cos) * 180 / Math.PI).ToString("0.#", CultureInfo.InvariantCulture));
            created = new(default, 0, pair, string.Empty, why, 0, 0, []);
        }
        else if (GetGapRejectionReason(pair, DimensionAnalysis.MaxCandidatePerpMm(DimensionAnalysis.ShareRoom(left, right))) is { } pairMiss)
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
            double maxOwnWall = HasAnyOwnWall(left, right, context.Own) ? 1.0 : 0.0;
            created = new(basePair, facesShare, pair, kind, null, massShare, maxOwnWall, []);
        }

        if (!counts.Exhaustive)
        {
            counts.Pairs.Add((left, right), created);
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

    private static bool HasAnyOwnWall(DimLine left, DimLine right, ILookup<long, PlanWallAxes.Axis> own)
        => HasAnyOwnWall(left, own) || HasAnyOwnWall(right, own);

    private static bool HasAnyOwnWall(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
        => line.BoundaryRawIds.Any(id => own[id].Any())
            || line.DimensionElementIds.Any(id => own[id].Any());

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

    private readonly record struct AxisSpec(double PerpInFrame, XYZ? FixedNormal, string Kind, bool CollectStays);

    private sealed record CachedPair(
        DimPairScore BasePair,
        double FacesShare,
        MergeFrame Pair,
        string Kind,
        StayReason? Reject,
        double MassShare,
        double MaxOwnWall,
        Dictionary<(long PerpKey, int NormalSign), DimLineCrowding.PreparedLine> PreparedAxes);

    private sealed class MergeCounts(bool exhaustive)
    {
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
                DimLineStyles.CrossMerge, "#" + first + "+" + second + " stay " + why.Text);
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
        reasons[code] = reasons.TryGetValue(code, out StayTally seen) && seen.Miss <= why.Miss
            ? seen with { Count = seen.Count + 1 }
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

    private static bool IsScoreRejected(DimLineScore line, DimPairScore pair)
        => pair.Total < DimensionThresholds.MergePairMinScore || line.Total < DimensionThresholds.MergeLineMinScore;

    internal static StayReason? ScoreRejection(DimLineScore line, DimPairScore pair)
    {
        double pairMin = DimensionThresholds.MergePairMinScore;
        double pairTotal = pair.Total;
        if (pairTotal < pairMin)
        {
            return StayReason.PairScore(DimLineScore.FormatValue(pairTotal), DimLineScore.FormatValue(pairMin),
                " " + pair.FormatFactors() + " short " + DimLineScore.FormatValue(pairMin - pairTotal) + (pair.Inputs is null ? string.Empty : " inputs: " + pair.Inputs));
        }

        double lineMin = DimensionThresholds.MergeLineMinScore;
        if (line.Total < lineMin)
        {
            return StayReason.LineScore(DimLineScore.FormatValue(line.Total), DimLineScore.FormatValue(lineMin),
                " " + line.FormatFactors() + " short " + DimLineScore.FormatValue(lineMin - line.Total) + " pair " + pair.FormatFactors());
        }

        return null;
    }

    internal static (DimPairScore BasePair, double FacesShare) CalculateBasePairScore(DimLine left, DimLine right, MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        bool opposingShift = left.HasOpposingShift(right);
        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        bool sharesRoom = SharesRoom(left, right);
        double? roomCenterMm = sharesRoom ? null : MeasureRoomCenterDistanceMm(left, right);
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, sharesRoom, roomCenterMm);
        double shift = DimPairScore.ShiftShare(left.Weight, right.Weight, opposingShift);
        double facesShare = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces);
        PlanWallAxes.WallCoverage wallBetween = PlanWallAxes.MeasureWallsBetween(pair.Frame.Span, pair.ItemSpan, walls);
        double centerDistanceMm = UnitManager.FootToWholeMm(PlanarMath.DistanceXy(left.CenterPoint, right.CenterPoint));
        double endGapMm = UnitManager.FootToWholeMm(Math.Max(0, -pair.AlongOverlap));
        DimPairScore basePair = DimPairScore.Calculate(rooms, shift) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(perpGapMm),
            Inputs = "Rooms(" + FormatRoomsInput(left, right, sharesRoom, roomCenterMm) + ") Overlap(" + UnitManager.FootToWholeMm(Math.Max(0, pair.AlongOverlap)) + "/" + UnitManager.FootToWholeMm(pair.ItemLength)
                + " mm of the shorter) Shift(opposing=" + opposingShift + ", weights=" + left.Weight + "/" + right.Weight + ") Collinearity(perp "
                + DimLineLogText.FormatMillimeters(perpGapMm) + " mm) WallBetween(" + wallBetween.Describe() + ") Duplicates(reference faces " + left.ReferenceAlongFt.Count + "/" + right.ReferenceAlongFt.Count + ") Center(distance " + centerDistanceMm + " mm) EndGap(" + endGapMm + " mm)",
            EndGap = DimPairScore.EndGapShare(endGapMm),
            WallBetween = wallBetween.Score,
            Duplicates = DimPairScore.DuplicatesShare(ReferencePlaced(left, left), ReferencePlaced(right, left)),
            Center = DimPairScore.CenterShare(centerDistanceMm),
        };
        return (basePair, facesShare);
    }

    internal static DimPairScore CompletePairScore(DimPairScore basePair, double facesShare, MergeFrame pair, DimLine left, DimLine right, SupportUsage supportUsage)
    {
        (double supportShare, string supportDetails) = supportUsage.MeasureSharedSupports(left, right);
        // Касание торцов — тот же вдоль-осевой признак пары, что и отбор кандидатов на этапе 12 (SharedFaceMerger.EndsMeet): +1 в Common, иначе −1 (нейтрально для максимума).
        bool endsTouch = VectorHelper.IsParallel(left.Direction, right.Direction) && pair.AreEndsMetMm(DimensionThresholds.CommonEndTouchMm);
        return basePair with
        {
            Common = DimPairScore.CommonShare(facesShare, supportShare, endsTouch ? 1 : -1),
            CommonDetails = "faces=" + DimLineScore.FormatValue(facesShare) + " bonus=" + DimLineScore.FormatValue(supportShare) + " " + supportDetails
                + " geo=" + DimLineLogText.FormatMillimeters(pair.EndsGapMm()) + "mm",
        };
    }

    private static string FormatRoomsInput(DimLine left, DimLine right, bool sharesRoom, double? roomCenterMm)
        => "#" + left.TraceId + " [" + DimLineSnapshots.FormatRoomIds(left) + "] vs #" + right.TraceId + " [" + DimLineSnapshots.FormatRoomIds(right) + "], shared=" + sharesRoom
            + (roomCenterMm is double distance ? ", center-dist " + distance + " mm" : string.Empty);

    // Позиции граней line вдоль оси frame, мм, по возрастанию; проекция та же, что у DimLine.ProjectInto.
    // Линия без владельцев граней даёт default: её грани сравниваются только по расстоянию (FaceDuplicateRule.IsDuplicate).
    private static FaceDuplicates.Placed[] ReferencePlaced(DimLine line, DimLine frame)
    {
        bool owned = line.ReferenceOwners.Count == line.ReferenceAlongFt.Count;
        var placed = new FaceDuplicates.Placed[line.ReferenceAlongFt.Count];
        for (int k = 0; k < placed.Length; k++)
        {
            double feet = line.ReferenceAlongFt[k];
            double mm = UnitManager.FootToMm(ReferenceEquals(line, frame)
                ? feet
                : SegmentMergePredicate.ProjectInto(frame.Direction, frame.ShiftNormal, line.Direction, line.ShiftNormal, feet, feet, line.PerpOffset).AlongMin);
            placed[k] = new(mm, owned ? line.ReferenceOwners[k] : default);
        }

        Array.Sort(placed, static (a, b) => a.Mm.CompareTo(b.Mm));
        return placed;
    }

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
        Func<string>? Misses = null)
    {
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

    private static void InsertSorted(List<DimLine> lines, DimLine merged)
    {
        int index = lines.BinarySearch(merged, LineScoreComparer);
        lines.Insert(index < 0 ? ~index : index, merged);
    }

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

    private static List<DimLine> MergeFixedPoint(
        IReadOnlyList<DimLine> rawLines,
        TraceIds traceIds,
        double padFt,
        Func<DimLine, DimLine, DimLine?> tryMerge)
    {
        var lines = new List<DimLine>(rawLines);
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
                    lines[idx] = merged with { TraceId = traceIds.Allocate(lines[idx].TraceId, lines[other].TraceId) };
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
                if (candidate > last && alive[candidate] && tryMerge(lines[idx], lines[candidate]) is DimLine result)
                {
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
        var visible = new List<DimLine>(lines.Count);
        var invisible = new List<DimLine>();

        foreach (DimLine line in lines)
        {
            if (line.Weight == BoundaryWeight.Invisible)
            {
                invisible.Add(line);
            }
            else
            {
                visible.Add(line);
            }
        }

        return (visible, invisible);
    }


    internal static StayReason? GetGapRejectionReason(MergeFrame pair, double perpMm)
    {
        double gapMm = DimensionThresholds.CollinearGapMm;
        if (!pair.AreParallelWithinGap(perpMm))
        {
            return StayReason.PerpOver(DimLineLogText.FormatFeetAsWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset)), DimLineLogText.FormatMillimeters(perpMm));
        }

        return pair.AreAlongRangesConnected(UnitManager.MmToFoot(gapMm))
            ? null
            : StayReason.AlongOver(DimLineLogText.FormatFeetAsWholeMm(Math.Abs(Math.Max(pair.ItemAlongMin - pair.Frame.AlongMax, pair.Frame.AlongMin - pair.ItemAlongMax))), DimLineLogText.FormatMillimeters(gapMm));
    }

    // Наименьшее расстояние между центрами помещений двух линий, мм; null — у какого-то помещения нет центра.
    internal static double? MeasureRoomCenterDistanceMm(DimLine left, DimLine right)
    {
        double? best = null;
        foreach (RoomRef room in left.Rooms)
        {
            foreach (RoomRef other in right.Rooms)
            {
                if (room.Center is not XYZ a || other.Center is not XYZ b)
                {
                    return null;
                }

                double distance = UnitManager.FootToWholeMm(PlanarMath.DistanceXy(a, b));
                best = best is double current ? Math.Min(current, distance) : distance;
            }
        }

        return best;
    }

    internal static bool SharesRoom(DimLine left, DimLine right)
    {
        IReadOnlyList<RoomRef> leftRooms = left.Rooms;
        IReadOnlyList<RoomRef> rightRooms = right.Rooms;
        foreach (RoomRef room in leftRooms)
        {
            foreach (RoomRef other in rightRooms)
            {
                if (room.Id == other.Id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static DimLine? TryMergeInside(
        DimLine left,
        DimLine right,
        DimLineContext context,
        double alongGapMm,
        double perpMm,
        bool smallRoom)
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
            if (RoomMergePair.GetAxisRejectionReason(pair, winnerAxis, walls, context.Own) is not null)
            {
                return null;
            }

            DimLine merged = WithPerimeterWallAxes(BuildMergedLine(pair, winnerAxis, preserveAxis: true), walls);
            return context.RecalculateScore(context.WithWallAxisGap(merged));
        }

        RoomLineCornerJoin.AxisSpan preferred = pair.CreateSpanAtOffset(pair.AxisPerp);
        (RoomLineCornerJoin.AxisSpan? walled, _, _) = RoomMergePair.ChooseWallConstrainedAxis(
            pair, preferred, walls, context.Own, allowShift: true);
        if (walled is not RoomLineCornerJoin.AxisSpan chosen)
        {
            return null;
        }

        RoomLineCornerJoin.AxisSpan axis = chosen.ShiftNormal.DotProduct(preferred.ShiftNormal) < 0 ? chosen.Reversed : chosen;

        return WithPerimeterWallAxes(BuildMergedLine(pair, axis), walls);
    }

    internal static DimLine WithPerimeterWallAxes(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        DimLine bare = line with { WallAxes = null };
        return line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
    }

    internal static DimLine BuildMergedLine(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, bool preserveAxis = false)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        XYZ direction = preserveAxis ? target.Direction : VectorHelper.MeanDirection(frame.Direction, item.Direction);
        XYZ shiftNormal = preserveAxis ? target.ShiftNormal : VectorHelper.ShiftToward(direction, target.ShiftNormal);
        (double alongMin, double alongMax, double perp) = preserveAxis
            ? (target.AlongMin, target.AlongMax, target.PerpOffset)
            : SegmentMergePredicate.ProjectInto(
                direction,
                shiftNormal,
                target.Direction,
                target.ShiftNormal,
                target.AlongMin,
                target.AlongMax,
                target.PerpOffset);
        DimLine[] lines = [frame, item];
        Dictionary<long, BoundaryWeightVote> votes = DimLine.UnionVotes(lines);
        (BoundaryWeight weight, long hostId, string why) = BoundaryWeightExtensions.ElectLineWeight(votes, frame.HostId)
            ?? (frame.Weight, frame.HostId, frame.WeightWhy);
        IReadOnlyList<ElementId> own = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)];
        Dictionary<long, string> adopted = DimLine.UnionAdopted(lines);
        foreach (ElementId id in own)
        {
            adopted.Remove(ElementIdHelper.GetRaw(id));
        }

        return new DimLine(direction, shiftNormal, alongMin, alongMax, perp, DimLine.UnionRooms(frame, item))
        {
            Weight = weight,
            HostId = hostId,
            WeightWhy = why,
            BuildingCenter = frame.BuildingCenter ?? item.BuildingCenter,
            ElementWeights = votes,
            EnteredRooms = DimLine.UnionEnteredRooms(frame, item),
            RoomlessSpans = [.. frame.RetainedRoomlessSpans(), .. item.RetainedRoomlessSpans()],
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Chords = UnionDistinctChords(frame.Chords, item.Chords),
            OwnBoundaryElementIds = own,
            Adopted = adopted,
            PerpendicularOnly = frame.PerpendicularOnly && item.PerpendicularOnly,
            CrossingFaceReferences = [.. frame.CrossingFaceReferences.Union(item.CrossingFaceReferences)],
            CornerFaceReferences = [.. frame.CornerFaceReferences.Union(item.CornerFaceReferences)],
            Oppose = frame.Oppose ?? item.Oppose,
        };
    }

    private static List<Line> UnionDistinctChords(IReadOnlyList<Line> left, IReadOnlyList<Line> right)
    {
        var chords = new List<Line>(left);
        foreach (Line chord in right)
        {
            if (!chords.Exists(have => ReferenceEquals(have, chord)))
            {
                chords.Add(chord);
            }
        }

        return chords;
    }
}
