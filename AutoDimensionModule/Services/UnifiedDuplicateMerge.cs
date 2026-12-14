using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class UnifiedDuplicateMerge
{
    private enum Removal
    {
        None,
        Trimmed,
        Line,
    }

    internal static RunLines Resolve(
        DimensionRunContext context,
        RunLines input,
        Func<IReadOnlyList<PlanLineDimensioner.PickedFace>, bool> hasOnlyAuxiliaryFaces)
    {
        var run = new MergeRun(context, input.PerimeterFirst);
        run.MergeAndRemoveDuplicates();
        return run.Complete(hasOnlyAuxiliaryFaces);
    }

    private static DimLine? BuildTrimmedLine(
        DimensionRunContext context,
        DimLine source,
        ChainFact fact,
        int[] keptIndices,
        IReadOnlyList<DimLine> working,
        int sourceIndex)
    {
        if (DimensionChainRequests.PrepareRetainedSource(source, context.ReferencesOf(source), fact, keptIndices, rememberRemoved: true) is not { } retained)
        {
            return null;
        }

        DimLine[] neighbours = [.. working.Where((_, i) => i != sourceIndex)];
        return DimensionChainRequests.ScoreRetainedSource(context, retained.Source, retained.References.Faces, neighbours);
    }

    private static (long, long) MeasureKey(WitnessFact witness) => (witness.HostId, (long)Math.Round(witness.AlongMm));

    private static PlanVerification.Measurements FilterExcused(
        PlanVerification.Measurements measurements,
        HashSet<((long, long), (long, long))> excused)
    {
        bool Kept(PlanMeasure measure) => !excused.Contains(((measure.HostA, measure.AlongA), (measure.HostB, measure.AlongB)));
        return measurements with { Lost = [.. measurements.Lost.Where(Kept)], ExactLost = [.. measurements.ExactLost.Where(Kept)] };
    }

    // State of one stage-12 run: the working lines and what earlier merges and removals have decided.
    private sealed class MergeRun
    {
        private readonly DimensionRunContext _context;
        private readonly SharedFaceMerger.MergeCache _mergeCache;
        private readonly List<DimLine> _working;
        private readonly Dictionary<DimLine, (ChainFact? Fact, int[] Order)> _factCache = [];
        private readonly Dictionary<(DimLine, DimLine), bool> _duplicatePairs = [];
        private readonly List<ChainFact> _originalFacts;
        private readonly double _averageScore;
        private readonly HashSet<((long, long), (long, long))> _excused = [];
        private readonly HashSet<string> _loggedRows = new(StringComparer.Ordinal);
        private readonly List<(int Chain, int Other, string Reason)> _issues = [];
        private readonly HashSet<DimLine> _attempted = [];
        private int _mergedCount;
        private int _removedFaces;
        private int _tiesKept;
        private int _droppedShort;
        private int _droppedAuxiliary;

        internal MergeRun(DimensionRunContext context, IEnumerable<DimLine> lines)
        {
            _context = context;
            _working = [.. lines.Select(context.Scoring.EnsureScored)];
            _mergeCache = new SharedFaceMerger.MergeCache(context);
            _originalFacts = new List<ChainFact>(_working.Count);
            double scoreSum = 0;
            int scoredCount = 0;
            foreach (DimLine line in _working)
            {
                if (line.Score is DimLineScore lineScore)
                {
                    scoreSum += lineScore.Total;
                    scoredCount++;
                }

                if (GetFactAndOrder(line).Fact is ChainFact fact)
                {
                    _originalFacts.Add(fact);
                }
                else
                {
                    DimLineJournal.LogStageMessage(DimLineStyles.References, "#" + line.TraceId + " no request: line too short");
                }
            }

            _averageScore = scoredCount > 0 ? Math.Round(scoreSum / scoredCount, MidpointRounding.AwayFromZero) : 0;
        }

        internal void MergeAndRemoveDuplicates()
        {
            int? trimming = null;
            while ((trimming ?? SelectNextLineIndex()) is int lineIndex)
            {
                if ((_attempted.Count == 0 && TryMergeNearestDuplicatePair())
                    || (trimming is null && SharedFaceMerger.TryMergeLine(_mergeCache, _working, lineIndex, DimLineStyles.References)))
                {
                    _mergedCount++;
                    _attempted.Clear();
                    trimming = null;
                    continue;
                }

                Removal removal = RemoveNextDuplicate(lineIndex);
                trimming = removal == Removal.Trimmed ? lineIndex : null;
                if (removal == Removal.None)
                {
                    _attempted.Add(_working[lineIndex]);
                }
                else
                {
                    _attempted.Clear();
                }
            }
        }

        private bool TryMergeNearestDuplicatePair()
        {
            var pairs = new List<(int Left, int Right, SharedFaceMerger.PairGeometry Geometry)>();
            for (int i = 0; i < _working.Count; i++)
            {
                DimLine left = _working[i];
                if (left.Weight == BoundaryWeight.Invisible)
                {
                    continue;
                }

                for (int j = i + 1; j < _working.Count; j++)
                {
                    DimLine right = _working[j];
                    if (right.Weight != BoundaryWeight.Invisible && (CanProcess(left) || CanProcess(right))
                        && HaveDuplicateSegment(left, right) && _mergeCache.GetPair(left, right) is { } geometry)
                    {
                        pairs.Add((i, j, geometry));
                    }
                }
            }

            if (pairs.Count == 0)
            {
                return false;
            }

            var support = new SupportUsage();
            foreach (DimLine line in _working)
            {
                support.Add(line);
            }

            ChainFact?[] facts = [.. _working.Select(line => GetFactAndOrder(line).Fact)];
            foreach (var pair in pairs.OrderBy(pair => pair.Geometry.DistanceSquared))
            {
                if (SharedFaceMerger.TryMergePair(_mergeCache, _working, pair.Left, pair.Right, pair.Geometry, support, facts))
                {
                    return true;
                }
            }

            return false;
        }

        private bool HaveDuplicateSegment(DimLine left, DimLine right)
        {
            if (!_duplicatePairs.TryGetValue((left, right), out bool duplicate))
            {
                var (first, firstOrder) = GetFactAndOrder(left);
                var (second, secondOrder) = GetFactAndOrder(right);
                duplicate = first is not null && second is not null && FaceKeepRules.AreComparableChains(first, second)
                    && FaceKeepRules.CollectDuplicateSegmentMatches(first, firstOrder, second, secondOrder).Count > 0;
                _duplicatePairs.Add((left, right), duplicate);
            }

            return duplicate;
        }

        private bool CanProcess(DimLine line) => line.Score is DimLineScore score
            && MergeScoreGate.IsProcessable(score.Total, _averageScore);

        // Drops unusable lines, writes the summary and verifies that no required measurement was lost.
        internal RunLines Complete(Func<IReadOnlyList<PlanLineDimensioner.PickedFace>, bool> hasOnlyAuxiliaryFaces)
        {
            List<DimLine> kept = DropUnusableLines(hasOnlyAuxiliaryFaces);
            List<DimLine> refreshed = kept.Count > 0 ? _context.Scoring.RefreshCrowding(kept) : kept;
            ChainFact[] originalArray = [.. _originalFacts];
            // Audit stays on _working, not kept: deliberate short and Auxiliary-only drops must not roll the view back.
            ChainFact[] retainedFacts = [.. _working.Select(line => GetFactAndOrder(line).Fact).OfType<ChainFact>()];
            PlanVerification.Measurements rawAudit = PlanVerification.VerifyMeasurements(originalArray, retainedFacts, unread: 0, _context.Scoring.TraceIds);
            PlanVerification.Measurements audit = FilterExcused(rawAudit, _excused);

            int requiredBefore = PlanCoverage.CollectMeasuredPairs(originalArray).Count;
            int requiredAfter = PlanCoverage.CollectMeasuredPairs(retainedFacts).Count;
            string summary = $"Segments: merged {_mergedCount}, removed faces {_removedFaces}, pieces {refreshed.Count}, dropped Auxiliary-only {_droppedAuxiliary}, dropped short {_droppedShort}, unresolved {_issues.Count}; before13 required {requiredBefore}, retained {requiredAfter}, exact changed {audit.ExactLost.Length}, lost {audit.Lost.Length}; ties kept {_tiesKept}.";
            _mergeCache.LogSummary();
            DimLineJournal.LogStageMessage(DimLineStyles.References, summary);
            WarnAboutIssues(summary);
            ThrowIfMeasurementsLost(audit, originalArray, retainedFacts);
            return RunLines.FromLines(refreshed);
        }

        private List<DimLine> DropUnusableLines(Func<IReadOnlyList<PlanLineDimensioner.PickedFace>, bool> hasOnlyAuxiliaryFaces)
        {
            var kept = new List<DimLine>(_working.Count);
            foreach (DimLine line in _working)
            {
                List<PlanLineDimensioner.PickedFace> faces = _context.FacesOf(line);
                if (hasOnlyAuxiliaryFaces(faces))
                {
                    _droppedAuxiliary++;
                    DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{line.TraceId} dropped: only Auxiliary faces left ({faces.Count} refs)");
                    continue;
                }

                kept.Add(line);
            }

            return kept;
        }

        private void WarnAboutIssues(string summary)
        {
            if (_issues.Count > 0)
            {
                string details = string.Join(Environment.NewLine, _issues.Select(issue => $"#{issue.Chain}/#{issue.Other}: {issue.Reason}"));
                CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(UnifiedDuplicateMerge), summary + Environment.NewLine + details, null);
            }
        }

        private static void ThrowIfMeasurementsLost(PlanVerification.Measurements audit, ChainFact[] originalFacts, ChainFact[] retainedFacts)
        {
            if (audit.MustRollback)
            {
                string details = string.Join(Environment.NewLine, audit.Lost.Select(measure => PlanCoverage.DescribeLostMeasure(measure, originalFacts, retainedFacts)));
                CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Error, nameof(UnifiedDuplicateMerge), "Segments: required measurements lost before placement:" + Environment.NewLine + details, null);
                throw new InvalidOperationException($"Удаление дублей граней потеряло измерение {audit.Lost[0]}. Изменения вида отменены.");
            }
        }

        private (ChainFact? Fact, int[] Order) GetFactAndOrder(DimLine line)
        {
            if (!_factCache.TryGetValue(line, out (ChainFact? Fact, int[] Order) cached))
            {
                ChainFact? fact = _mergeCache.GetFact(line);
                int[] order = fact is null
                    ? []
                    : [.. Enumerable.Range(0, fact.Witnesses.Count).OrderBy(k => fact.Witnesses[k].AlongMm)];
                cached = (fact, order);
                _factCache[line] = cached;
            }

            return cached;
        }

        private void LogOnce(string message)
        {
            if (_loggedRows.Add(message))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, message);
            }
        }

        private int? SelectNextLineIndex()
        {
            int bestIndex = -1;
            double bestScore = double.PositiveInfinity;
            for (int i = 0; i < _working.Count; i++)
            {
                DimLine candidate = _working[i];
                if (_attempted.Contains(candidate) || !CanProcess(candidate))
                {
                    continue;
                }

                DimLineScore score = candidate.Score!.Value;

                if (bestIndex < 0 || score.Total < bestScore)
                {
                    bestIndex = i;
                    bestScore = score.Total;
                }
            }

            return bestIndex >= 0 ? bestIndex : null;
        }

        private Removal RemoveNextDuplicate(int lineIndex)
        {
            (ChainFact?[] facts, int[][] orders) = ReadWitnessPairFacts();
            if (facts[lineIndex] is not ChainFact line)
            {
                return Removal.None;
            }

            int[] order = orders[lineIndex];
            for (int j = 0; j < facts.Length; j++)
            {
                if (j == lineIndex || facts[j] is not ChainFact other || !FaceKeepRules.AreComparableChains(line, other))
                {
                    continue;
                }

                var removed = new HashSet<int>();
                string pair = $"#{line.TraceId} vs #{other.TraceId}";
                foreach (var span in FaceKeepRules.CollectDuplicateSegmentMatches(line, order, other, orders[j]))
                {
                    int start = order[span.Start];
                    int end = order[span.End];
                    double from = line.Witnesses[start].AlongMm;
                    double to = line.Witnesses[end].AlongMm;
                    string segment = $"dup {Math.Abs(to - from):0} mm @{from:0}..{to:0}";
                    if (line.Score is null || other.Score is null)
                    {
                        LogOnce($"{segment} {pair} kept: no score");
                        _issues.Add((line.TraceId, other.TraceId, "line score unavailable"));
                        break;
                    }

                    int left = FaceKeepRules.CompareWitnessPriority(line, start, other, span.OtherStart);
                    int right = FaceKeepRules.CompareWitnessPriority(line, end, other, span.OtherEnd);
                    string priorities = $"L {CompareFace(start, span.OtherStart, left)} R {CompareFace(end, span.OtherEnd, right)}";
                    if (left == 0 && right == 0)
                    {
                        _tiesKept++;
                        LogOnce($"{segment} kept on #{line.TraceId}: tie with #{other.TraceId} {priorities}");
                        continue;
                    }

                    string comparison = $"{segment} {pair} {priorities}";
                    if (left > 0 || right > 0)
                    {
                        string wins = left > 0 && right > 0 ? "both" : left > 0 ? "L" : "R";
                        LogOnce($"{comparison} kept: {wins} higher");
                        continue;
                    }

                    bool removable = false;
                    for (int pos = span.Start; pos <= span.End; pos++)
                    {
                        int witness = order[pos];
                        if (!FaceKeepRules.HasProtectedConnectorIncident(facts, lineIndex, witness, order, LogOnce))
                        {
                            removed.Add(witness);
                            removable = true;
                        }
                    }

                    LogOnce($"{comparison} " + (removable ? "trim candidate" : "kept: protected connector"));

                    string CompareFace(int a, int b, int result)
                    {
                        string sign = result > 0 ? ">" : result < 0 ? "<" : "=";
                        double first = FaceKeepRules.WitnessScore(line, a);
                        double second = FaceKeepRules.WitnessScore(other, b);
                        double diff = first - second;
                        string shift = diff == 0 || Math.Abs(diff) < DimensionThresholds.DimLineScoreTieShare
                            ? FormattableString.Invariant($" shift {line.ShiftScore:0.##}{sign}{other.ShiftScore:0.##}")
                            : "";
                        string separator = shift.Length == 0 ? sign : "/";
                        return FormattableString.Invariant($"{FaceKeepRules.FacePriority(line, a)}({first:0.##}){separator}{FaceKeepRules.FacePriority(other, b)}({second:0.##}){shift}");
                    }
                }

                if (removed.Count == 0)
                {
                    continue;
                }

                CleanCutEnds(facts, lineIndex, order, removed);
                if (removed.Count == 0)
                {
                    LogOnce($"dup {pair} kept: preserve end segment");
                    continue;
                }

                Removal result = ApplySegmentRemoval(lineIndex, line, removed, other);
                if (result != Removal.None)
                {
                    return result;
                }
                LogOnce($"dup {pair} kept: trim failed");
            }

            return Removal.None;
        }

        private void CleanCutEnds(ChainFact?[] facts, int lineIndex, int[] order, HashSet<int> removed)
        {
            ChainFact line = facts[lineIndex]!;
            int[] remaining = [.. Enumerable.Range(0, order.Length).Where(p => !removed.Contains(order[p]))];
            if (remaining.Length == 0)
            {
                return;
            }

            var orphaned = new List<int>(2);
            foreach (int pos in new[] { remaining[0], remaining[^1] }.Distinct())
            {
                int witness = order[pos];
                long host = line.Witnesses[witness].HostId;
                if (host != 0 && (SameRemovedHost(pos - 1) || SameRemovedHost(pos + 1))
                    && !FaceKeepRules.HasProtectedConnectorIncident(facts, lineIndex, witness, order, LogOnce))
                {
                    orphaned.Add(witness);
                }

                bool SameRemovedHost(int p) => p >= 0 && p < order.Length && removed.Contains(order[p])
                    && line.Witnesses[order[p]].HostId == host;
            }

            removed.UnionWith(orphaned);
            // A different host alone beyond the cut still measures the adjacent non-duplicate segment.
            if (remaining.Length == 1 && orphaned.Count == 0)
            {
                int pos = remaining[0];
                if (pos == 0 || pos == order.Length - 1)
                {
                    removed.Remove(order[pos == 0 ? 1 : pos - 1]);
                }
            }
        }

        private Removal ApplySegmentRemoval(int lineIndex, ChainFact line, HashSet<int> removed, ChainFact winner)
        {
            int[] kept = [.. Enumerable.Range(0, line.Witnesses.Count).Where(i => !removed.Contains(i))];
            DimLine? trimmed = null;
            if (kept.Length >= 2)
            {
                trimmed = BuildTrimmedLine(_context, _working[lineIndex], line, kept, _working, lineIndex);
                if (trimmed is null)
                {
                    return Removal.None;
                }
            }

            foreach (int i in removed)
            {
                RecordExcused(line, i);
            }
            _removedFaces += removed.Count;
            string faces = string.Join(", ", removed.Select(i => FaceKeepRules.FormatWitness(line.Witnesses[i])));
            LogOnce($"segment faces {faces} removed from #{line.TraceId}, duplicate on #{winner.TraceId}");

            if (trimmed is not null)
            {
                var (fact, order) = GetFactAndOrder(trimmed);
                if (fact is not null && !FaceKeepRules.HasOnlyShortSegments(fact, order))
                {
                    _working[lineIndex] = trimmed;
                    return Removal.Trimmed;
                }

                RecordExcusedAll(line);
                _droppedShort++;
                LogOnce($"#{line.TraceId} dropped: only segments <= {DimensionThresholds.RetainedMaxShortSegmentMm:0} mm left");
            }

            _working.RemoveAt(lineIndex);
            return Removal.Line;
        }

        private (ChainFact?[] Facts, int[][] Orders) ReadWitnessPairFacts()
        {
            var facts = new ChainFact?[_working.Count];
            var orders = new int[_working.Count][];
            for (int i = 0; i < _working.Count; i++)
            {
                (ChainFact? fact, int[] order) = GetFactAndOrder(_working[i]);
                if (fact is not null && fact.Witnesses.Count >= 2)
                {
                    facts[i] = fact;
                    orders[i] = order;
                }
                else
                {
                    orders[i] = [];
                }
            }

            return (facts, orders);
        }

        private void RecordExcused(ChainFact chain, int removedIndex)
        {
            WitnessFact removed = chain.Witnesses[removedIndex];
            for (int k = 0; k < chain.Witnesses.Count; k++)
            {
                if (k == removedIndex)
                {
                    continue;
                }

                WitnessFact other = chain.Witnesses[k];
                _excused.Add((MeasureKey(removed), MeasureKey(other)));
                _excused.Add((MeasureKey(other), MeasureKey(removed)));
            }
        }

        private void RecordExcusedAll(ChainFact chain)
        {
            for (int i = 0; i < chain.Witnesses.Count; i++)
            {
                RecordExcused(chain, i);
            }
        }
    }
}
