using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Merging;

internal static class SharedFaceMerger
{
    private readonly record struct MergeCandidate(
        int Left,
        int Right,
        MergeFrame Frame,
        double DistanceSquared,
        DimPairScore Pair,
        double PartnerLineScore,
        int BestRank);

    internal static bool TryMergeLine(MergeCache cache, List<DimLine> lines, int lineIndex)
    {
        DimLine source = lines[lineIndex];
        if (source.Weight == BoundaryWeight.Invisible)
        {
            return false;
        }

        ChainFact? sourceFact = cache.GetFact(source);
        PreparedDimensionReferences sourceRefs = cache.Context.ReferencesOf(source);
        SupportUsage support = SupportUsage.FromLines(lines);

        XYZ[] removedCenters = [.. NonGridCenters(ResolveRemovedFaces(cache.Context, source, sourceRefs.Faces))];
        var candidates = new List<MergeCandidate>();
        for (int j = 0; j < lines.Count; j++)
        {
            if (j == lineIndex)
            {
                continue;
            }

            DimLine other = lines[j];
            if (other.Weight == BoundaryWeight.Invisible)
            {
                continue;
            }

            XYZ[] otherCenters = cache.GetPairingFaceCenters(other);
            FaceKeepRules.FaceRank? bestRank = FindBestCoincidingRank(sourceFact, sourceRefs, otherCenters);
            bool coincides = bestRank is not null
                || removedCenters.Any(center => FaceCoincidesWithAny(center, otherCenters))
                || EndsMeet(cache, source, other);
            if (!coincides)
            {
                continue;
            }

            int leftIndex = Math.Min(lineIndex, j);
            int rightIndex = Math.Max(lineIndex, j);
            DimLine left = lines[leftIndex];
            DimLine right = lines[rightIndex];
            if (cache.GetPair(left, right) is not PairGeometry geometry)
            {
                continue;
            }

            if (AcceptedPairScore(cache, left, right, geometry, support) is not { } pair)
            {
                continue;
            }

            double partnerScore = cache.CurrentTotal(other, lines);
            candidates.Add(new MergeCandidate(
                leftIndex,
                rightIndex,
                geometry.Frame,
                geometry.DistanceSquared,
                pair,
                partnerScore,
                bestRank is { } r ? (int)r : int.MaxValue));
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        ChainFact?[] facts = [.. lines.Select(cache.GetFact)];
        foreach (MergeCandidate candidate in candidates
                     .OrderByDescending(static pair => pair.PartnerLineScore)
                     .ThenBy(static pair => pair.BestRank)
                     .ThenBy(static pair => pair.DistanceSquared)
                     .ThenByDescending(static pair => pair.Pair.Total)
                     .ThenBy(static pair => pair.Left)
                     .ThenBy(static pair => pair.Right))
        {
            if (TryCommitPair(cache, lines, candidate.Left, candidate.Right, candidate.Frame, candidate.Pair, facts))
            {
                return true;
            }
        }

        return false;
    }

    private static DimPairScore? AcceptedPairScore(MergeCache cache, DimLine left, DimLine right, PairGeometry geometry, SupportUsage support)
    {
        DimPairScore pair = RoomMergePair.CompletePairScore(geometry.BaseScore, geometry.FacesShare, geometry.Frame, left, right, support,
            includeDetails: DimLineJournal.IsStageLogEnabled(DimLineStyles.References));
        if (MergeScoreGate.Pair(pair) is not { } rejected)
        {
            return pair;
        }

        cache.Skip(left, right, rejected.Text);
        return null;
    }

    internal static bool TryMergePair(MergeCache cache, List<DimLine> lines, int leftIndex, int rightIndex,
        PairGeometry geometry, SupportUsage support, ChainFact?[] facts)
    {
        return AcceptedPairScore(cache, lines[leftIndex], lines[rightIndex], geometry, support) is { } pair
            && TryCommitPair(cache, lines, leftIndex, rightIndex, geometry.Frame, pair, facts);
    }

    private static bool TryCommitPair(MergeCache cache, List<DimLine> lines, int leftIndex, int rightIndex,
        MergeFrame frame, DimPairScore pair, ChainFact?[] facts)
    {
        DimLine left = lines[leftIndex];
        DimLine right = lines[rightIndex];
        DimLine[] neighbours = [.. lines.Where((_, index) => index != leftIndex && index != rightIndex)];
        if (ChooseAxis(cache, frame, leftIndex, rightIndex, left, right, neighbours, pair, facts) is not MergePlan plan)
        {
            return false;
        }

        Commit(leftIndex, rightIndex, plan);
        foreach (var (other, next) in plan.FollowUps)
        {
            Commit(lines.FindIndex(line => ReferenceEquals(line, other)), lines.Count - 1, next);
        }

        return true;

        void Commit(int i, int j, MergePlan step)
        {
            if (step.Selection.Changed)
            {
                int a = lines[i].TraceId;
                int b = lines[j].TraceId;
                cache.RecordSelection(a, b, step.Selection);
                DimLineJournal.LogStageMessage(DimLineStyles.References,
                    $"#{a}+#{b} nearest to axis: {step.Selection.Describe()}");
            }

            ApplyMerge(cache, lines, i, j, step.Line, step.PairScore);
        }
    }

    private static FaceKeepRules.FaceRank? FindBestCoincidingRank(
        ChainFact? sourceFact,
        PreparedDimensionReferences sourceRefs,
        XYZ[] otherCenters)
    {
        if (sourceFact is null || sourceFact.Witnesses.Count != sourceRefs.Faces.Count)
        {
            return null;
        }

        FaceKeepRules.FaceRank? best = null;
        for (int k = 0; k < sourceRefs.Faces.Count; k++)
        {
            if (sourceRefs.Faces[k].Host == WitnessHost.Grid)
            {
                continue;
            }

            XYZ center = VectorHelper.CalculateCentroid(sourceRefs.Faces[k].Corners);
            if (!FaceCoincidesWithAny(center, otherCenters))
            {
                continue;
            }

            FaceKeepRules.FaceRank rank = FaceKeepRules.FacePriority(sourceFact, k);
            if (best is null || rank < best.Value)
            {
                best = rank;
            }
        }

        return best;
    }

    private static IEnumerable<XYZ> NonGridCenters(IEnumerable<PlanLineDimensioner.PickedFace> faces)
        => faces.Where(static face => face.Host != WitnessHost.Grid)
            .Select(static face => VectorHelper.CalculateCentroid(face.Corners));

    private static IEnumerable<PlanLineDimensioner.PickedFace> ResolveRemovedFaces(
        DimensionRunContext context, DimLine line, IReadOnlyList<PlanLineDimensioner.PickedFace> retainedFaces)
    {
        if (line.RemovedReferenceKeys.Count == 0)
        {
            return [];
        }

        HashSet<string> retained = [.. retainedFaces.Select(static face => face.StableKey)];
        return context.Faces.Resolve(line.RemovedReferenceKeys).Where(face => !retained.Contains(face.StableKey));
    }

    private static void ApplyMerge(MergeCache cache, List<DimLine> lines, int leftIndex, int rightIndex, DimLine joinedLine, double pairScore)
    {
        int leftId = lines[leftIndex].TraceId;
        int rightId = lines[rightIndex].TraceId;
        RetainedMerge.Commit(cache.Context, lines, leftIndex, rightIndex, joinedLine, DimLineStyles.References,
            joined => $"#{leftId}+#{rightId}->#{joined.TraceId} pair {DimLineScore.FormatValue(pairScore)}, line {DimLineScore.FormatValue(joined.Score!.Value.Total)}");
    }

    internal readonly record struct PairGeometry(MergeFrame Frame, double DistanceSquared, DimPairScore BaseScore, double FacesShare);

    // A surviving line's geometry and retained references stay fixed. Only the live neighbours and support usage change.
    internal sealed class MergeCache(DimensionRunContext context)
    {
        private readonly List<(int Left, int Right, MergeFaceSelection Selection)> _accepted = [];

        internal void RecordSelection(int left, int right, MergeFaceSelection selection)
            => _accepted.Add((left, right, selection));

        internal ChainFact ApplySelections(ChainFact source)
        {
            foreach (var (left, right, selection) in _accepted)
            {
                if (Context.Scoring.TraceIds.DescendsFrom(left, source.TraceId)
                    || Context.Scoring.TraceIds.DescendsFrom(right, source.TraceId))
                {
                    source = selection.Replace(source);
                }
            }

            return source;
        }

        private readonly Dictionary<(DimLine Left, DimLine Right), PairGeometry?> _pairs = [];
        private readonly Dictionary<DimLine, ChainFact?> _facts = [];
        private readonly Dictionary<DimLine, DimLineCrowding.PreparedLine> _crowding = [];
        private readonly Dictionary<DimLine, XYZ[]> _pairingFaceCenters = [];

        private readonly HashSet<(int Left, int Right, string Reason)> _skipped = [];
        private int _farGapSkipped;

        internal DimensionRunContext Context { get; } = context;

        internal void LogSummary()
        {
            if (_farGapSkipped > 0)
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, $"merge skipped: far gap x{_farGapSkipped}");
            }
        }

        // Pairs with coinciding faces that were not merged: one journal line per pair and reason.
        internal void Skip(DimLine left, DimLine right, string reason)
        {
            if (_skipped.Add((left.TraceId, right.TraceId, reason)))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{left.TraceId}+#{right.TraceId} merge skipped: {reason}");
            }
        }

        internal PairGeometry? GetPair(DimLine left, DimLine right)
        {
            if (!_pairs.TryGetValue((left, right), out PairGeometry? found))
            {
                MergeFrame frame = MergeFrame.Create(left, right);
                double maxPerpMm = DimensionAnalysis.MaxMergePerpMm(left, right, Context.Scoring.Own);
                if (RoomMergePair.GetGapRejectionReason(frame, maxPerpMm) is { } gapMiss)
                {
                    double nearMissLimit = gapMiss.Kind == StayKind.Perp ? maxPerpMm : DimensionThresholds.CollinearGapMm;
                    if (gapMiss.Miss <= nearMissLimit)
                    {
                        Skip(left, right, gapMiss.Text);
                    }
                    else if (_skipped.Add((left.TraceId, right.TraceId, "far-gap")))
                    {
                        _farGapSkipped++;
                    }
                }
                else
                {
                    double along = Math.Max(0, -frame.AlongOverlap);
                    double across = frame.Frame.PerpOffset - frame.ItemPerpOffset;
                    (DimPairScore score, double facesShare) = RoomMergePair.CalculateBasePairScore(left, right, frame, Context.Scoring.GapWalls);
                    found = new(frame, along * along + across * across, score, facesShare);
                }

                _pairs.Add((left, right), found);
            }

            return found;
        }

        internal ChainFact? GetFact(DimLine line)
        {
            if (!_facts.TryGetValue(line, out ChainFact? fact))
            {
                fact = DimensionChainRequests.CreateRetainedChainFact(Context, line, Context.ReferencesOf(line));
                _facts.Add(line, fact);
            }

            return fact;
        }

        internal XYZ[] GetPairingFaceCenters(DimLine line)
        {
            if (!_pairingFaceCenters.TryGetValue(line, out XYZ[]? centers))
            {
                centers = PairingFaceCenters(Context, line);
                _pairingFaceCenters.Add(line, centers);
            }

            return centers;
        }

        internal double CurrentTotal(DimLine line, IReadOnlyList<DimLine> lines)
        {
            if (!_crowding.TryGetValue(line, out DimLineCrowding.PreparedLine prepared))
            {
                prepared = DimLineCrowding.Prepare(line, Context.Scoring.GapObstacles);
                _crowding.Add(line, prepared);
            }

            return DimLineCrowding.RecalculateCrowdingAndCrossings(prepared, lines).Score!.Value.Total;
        }
    }

    private sealed record MergePlan(DimLine Line, double PairScore, MergeFaceSelection Selection,
        IReadOnlyList<(DimLine Other, MergePlan Step)> FollowUps);

    private static MergePlan? ChooseAxis(
        MergeCache cache,
        MergeFrame frame,
        int leftIndex,
        int rightIndex,
        DimLine left,
        DimLine right,
        DimLine[] neighbours,
        DimPairScore pair,
        ChainFact?[] allFacts,
        bool fixedAxis = false)
    {
        DimensionRunContext context = cache.Context;
        PreparedDimensionReferences references = context.MergeReferences(left, right);
        if (references.Faces.Count < 2)
        {
            cache.Skip(left, right, "fewer than 2 reference faces");
            return null;
        }

        if (allFacts[leftIndex] is not ChainFact first || allFacts[rightIndex] is not ChainFact second)
        {
            cache.Skip(left, right, "no chain fact for a parent");
            return null;
        }

        ChainFact[] parents = [first, second];
        DimLine? best = null;
        MergePlan? plan = null;
        MergeCache? trialCache = null;
        bool log = DimLineJournal.IsStageLogEnabled(DimLineStyles.References);
        List<(string Axis, string Reason)>? why = null;
        bool hasValidGeometry = false;
        IEnumerable<MergeAxisSearch.Trial> Trials()
        {
            if (fixedAxis)
            {
                yield return new(frame.Frame.PerpOffset, "occupied");
                yield break;
            }

            var budget = new MergeAxisBudget();
            foreach (double offset in RoomMergePair.EnumeratePlanAxisOffsets(frame))
            {
                yield return new(offset, "base");
                budget.Record(best?.Score?.Total + pair.Total);
                if (budget.Done)
                {
                    yield break;
                }
            }

            // Scan walls only when the three ordinary axes have not ended the search.
            (bool floorRule, double? floorPerp, string? floorMiss) = RoomMergePair.FindWallFloorOffset(frame, context.Scoring.GapWalls);
            if (floorPerp is double floor && RoomMergePair.IsExtraOffset(frame, floor))
            {
                yield return new(floor, "floor");
                budget.Record(best?.Score?.Total + pair.Total);
                if (budget.Done)
                {
                    yield break;
                }
            }
            else if (log && floorRule && floorPerp is null)
            {
                (why ??= []).Add(("floor", floorMiss ?? string.Empty));
            }

            var search = new MergeAxisSearch(frame, context.Scoring, neighbours, left, right, [])
            {
                Best = best,
                HasValidGeometry = hasValidGeometry,
            };
            foreach (var trial in search.Additional(floorPerp))
            {
                yield return trial;
                budget.Record(best?.Score?.Total + pair.Total);
                if (budget.Done)
                {
                    yield break;
                }

                search.Best = best;
            }
        }

        double bestOffset = 0;
        RoomMergePair.WallRange? bestRange = null;
        // The own-wall stretch of the pair, read once: a trial axis inside it needs no wall scan.
        RoomMergePair.WallRange? ownRange = RoomMergePair.FindOwnWallRange(frame, context.Scoring.Own);
        IEnumerable<MergeAxisSearch.Trial> WithFinalNormal()
        {
            foreach (var trial in Trials())
            {
                yield return trial;
            }

            if (best is not null && RoomMergePair.ShouldReverseWinner(best, context.Scoring))
            {
                yield return new(bestOffset, "reverse", bestRange, Reverse: true);
            }
        }

        foreach (var trial in WithFinalNormal())
        {
            var (axis, frameOffset, axisMiss) = RoomMergePair.EvaluatePlanMergeAxis(frame, trial.Offset, context.Scoring, neighbours,
                trial.Range, trial.Reverse, DimLineStyles.References, ownRange);
            if (axisMiss is not null)
            {
                Reject(axisMiss);
                continue;
            }

            if (ClosesOpposingGap(left, axis, neighbours) || ClosesOpposingGap(right, axis, neighbours))
            {
                Reject("opposing line clearance");
                continue;
            }

            hasValidGeometry = true;
            DimLine built = RoomMergePair.BuildPlanLine(frame, axis, context.Scoring.GapWalls, roomOutlines: context.Scoring.RoomOutlines);
            var selection = new MergeFaceSelection();
            (DimLine? scored, ChainFact? fact, string? joinMiss) = RetainedMerge.Evaluate(
                context, built, references, parents, neighbours, selection);
            if (scored is null)
            {
                Reject(joinMiss!);
                continue;
            }

            DimLineScore score = scored.Score!.Value;
            if (MergeScoreGate.Line(score, pair, frame.HasOpposingShift, MergeScoreGate.ParentMinDensity(left, right)) is { } lineReject)
            {
                Reject(lineReject.Text);
            }
            else if (!trial.Reverse && best is not null && score.Total <= best.Score!.Value.Total)
            {
                Reject("not better than the best axis so far");
            }
            else if (FaceKeepRules.BreaksUniqueConnectorSegment(allFacts, leftIndex, rightIndex, fact!)
                || FaceKeepRules.BreaksUniqueConnectorSegment(allFacts, rightIndex, leftIndex, fact!))
            {
                Reject("breaks unique connector segment");
            }
            else if (AddsDuplicateSegments(cache, first, second, fact!, neighbours))
            {
                Reject("adds duplicate segments");
            }
            else
            {
                DimLine candidate = scored with
                {
                    ReferenceKeys = [.. fact!.Witnesses.OrderBy(static witness => witness.AlongMm).Select(static witness => witness.ReferenceKey)],
                    RemovedReferenceKeys = [.. left.RemovedReferenceKeys.Union(right.RemovedReferenceKeys, StringComparer.Ordinal)],
                };
                IReadOnlyList<(DimLine Other, MergePlan Step)> followUps = [];
                if (!fixedAxis && !RoomLineMerger.TryCompleteAxis(candidate, neighbours,
                    (current, other, rest) => TryJoinOnAxis(trialCache ??= new MergeCache(context), current, other, rest),
                    static step => step.Line, out followUps))
                {
                    Reject("occupied axis");
                    continue;
                }

                bestOffset = frameOffset;
                bestRange = trial.Range;
                best = candidate;
                plan = new(candidate, pair.Total, selection, followUps);
            }

            // The text is built only for a rejected axis, so accepted pairs pay nothing for the journal.
            void Reject(string reason)
            {
                if (log)
                {
                    (why ??= []).Add(("axis " + DimLineScore.FormatValue(UnitManager.FootToMm(frameOffset)), reason));
                }
            }
        }

        if (best is null && log)
        {
            var groups = (why ?? []).GroupBy(static miss => miss.Reason);
            cache.Skip(left, right, string.Join("; ", groups.Select(static group =>
                string.Join(", ", group.Select(static miss => miss.Axis)) + ": " + group.Key)));
        }
        return plan;
    }

    // Проверяем порядок осей до склейки. После перехода через соседа он уже позади новой оси.
    internal static bool ClosesOpposingGap(DimLine parent, AxisSpan axis, DimLine[] neighbours)
    {
        double shift = axis.PerpOffset * axis.ShiftNormal.DotProduct(parent.ShiftNormal) - parent.PerpOffset;
        if (shift <= SegmentMergePredicate.AlmostEqualTolerance)
        {
            return false;
        }

        double floor = UnitManager.MmToFoot(DimensionThresholds.MergeFrontFloorMm);
        foreach (DimLine other in neighbours)
        {
            if (!parent.HasOpposingShift(other) || !VectorHelper.IsParallel(parent.Direction, other.Direction))
            {
                continue;
            }

            (double overlap, double ahead) = RoomMergePair.AheadAndOverlap(parent.Span, other);
            if (overlap > SegmentMergePredicate.AlmostEqualTolerance && ahead > SegmentMergePredicate.AlmostEqualTolerance
                && ahead - shift < floor - SegmentMergePredicate.AlmostEqualTolerance)
            {
                return true;
            }
        }

        return false;
    }

    private static MergePlan? TryJoinOnAxis(MergeCache trialCache, DimLine current, DimLine other, DimLine[] rest)
    {
        ChainFact? a = trialCache.GetFact(other);
        ChainFact? b = trialCache.GetFact(current);
        if (a is null || b is null)
        {
            return null;
        }

        XYZ[] centers = trialCache.GetPairingFaceCenters(other);
        bool related = trialCache.GetPairingFaceCenters(current).Any(center => FaceCoincidesWithAny(center, centers))
            || EndsMeet(trialCache, current, other) || FaceDuplicates.Collect(a, b).Length > 0;
        if (!related || trialCache.GetPair(other, current) is not PairGeometry geometry
            || AcceptedPairScore(trialCache, other, current, geometry, SupportUsage.FromLines([other, current, .. rest])) is not { } extra)
        {
            return null;
        }

        return ChooseAxis(trialCache, geometry.Frame, 0, 1, other, current, rest, extra,
            [a, b, .. rest.Select(trialCache.GetFact)], fixedAxis: true);
    }

    private static bool AddsDuplicateSegments(MergeCache cache, ChainFact first, ChainFact second, ChainFact joined, DimLine[] neighbours)
    {
        foreach (DimLine line in neighbours)
        {
            if (cache.GetFact(line) is not ChainFact other || FaceDuplicates.Collect(joined, other) is not { Length: > 0 } after)
            {
                continue;
            }

            // The candidate has no trace ID yet. Match against the same neighbour and either parent.
            FaceDuplicates.Duplicate[] before =
            [
                .. FaceDuplicates.Collect(first, other).Concat(FaceDuplicates.Collect(second, other))
                    .Select(duplicate => duplicate with { Left = joined.TraceId }),
            ];
            if (FaceDuplicates.HasNewSegments(before, after))
            {
                return true;
            }
        }

        return false;
    }

    // Грани линии для подбора пар склейки DimStep.Dimensions: текущие не-Grid грани плюс снятые дубли (RemovedReferenceKeys), по центрам в плане.
    private static XYZ[] PairingFaceCenters(DimensionRunContext context, DimLine line)
    {
        List<PlanLineDimensioner.PickedFace> faces = context.FacesOf(line);
        return [.. NonGridCenters(faces.Concat(ResolveRemovedFaces(context, line, faces)))];
    }

    // Запасной признак пары, когда общей грани нет (грань снята или передана раньше): параллельные линии стыкуются концами,
    // ближайшие концы вдоль оси различаются не больше чем на CommonEndTouchMm. Зазор поперёк и баллы проверяются дальше как обычно.
    private static bool EndsMeet(MergeCache cache, DimLine left, DimLine right)
    {
        if (!VectorHelper.IsParallel(left.Direction, right.Direction))
        {
            return false;
        }

        MergeFrame frame = MergeFrame.Create(left, right);
        double gapMm = frame.EndsGapMm();
        if (frame.AreEndsMetMm(DimensionThresholds.CommonEndTouchMm))
        {
            return true;
        }

        // Близкая пара без общей грани и без стыка концов: одна строка журнала, чтобы видеть, почему она не рассматривалась.
        if (gapMm <= DimensionThresholds.NearMissEndsMm
            && UnitManager.WholeMmWithin(frame.Frame.PerpOffset, frame.ItemPerpOffset, DimensionThresholds.NearMissEndsMm))
        {
            cache.Skip(left, right, $"no shared face, ends {DimLineScore.FormatValue(gapMm)}>{DimensionThresholds.CommonEndTouchMm} mm");
        }

        return false;
    }

    private static bool FaceCoincidesWithAny(XYZ faceCenter, XYZ[] others)
    {
        foreach (XYZ other in others)
        {
            double distanceMm = UnitManager.FootToMm(PlanarMath.DistanceXy(faceCenter, other));
            if (FaceDuplicateRule.IsGeometric(distanceMm))
            {
                return true;
            }
        }

        return false;
    }
}
