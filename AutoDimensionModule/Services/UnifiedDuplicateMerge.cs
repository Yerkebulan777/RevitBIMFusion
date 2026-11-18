using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class UnifiedDuplicateMerge
{
    private readonly record struct WinnerMatch(
        int WinnerIndex,
        int WinnerWitness,
        int Priority,
        string WinnerKey);

    internal static RunLines Resolve(
        DimensionRunContext context,
        RunLines input,
        Func<IReadOnlyList<PlanLineDimensioner.PickedFace>, bool> hasOnlyAuxiliaryFaces)
    {
        List<DimLine> working = [.. input.PerimeterFirst.Select(context.Scoring.EnsureScored)];
        var mergeCache = new SharedFaceMerger.MergeCache(context);
        var factCache = new Dictionary<DimLine, (ChainFact? Fact, int[] Order)>();
        var originalFacts = new List<ChainFact>(working.Count);
        var originalLengthByTraceId = new Dictionary<int, double>(working.Count);
        double scoreSum = 0;
        int scoredCount = 0;
        foreach (DimLine line in working)
        {
            originalLengthByTraceId[line.TraceId] = line.Length;
            if (line.Score is DimLineScore lineScore)
            {
                scoreSum += lineScore.Total;
                scoredCount++;
            }

            if (GetFactAndOrder(line).Fact is ChainFact fact)
            {
                originalFacts.Add(fact);
            }
            else
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, "#" + line.TraceId + " no request: line too short");
            }
        }

        double averageScore = scoredCount > 0 ? scoreSum / scoredCount : 0;
        var keptAsWinner = new HashSet<(int TraceId, string StableKey)>();
        var blocked = new HashSet<(int TraceId, string StableKey)>();
        var excused = new HashSet<((long, long), (long, long))>();
        var ledgerRows = new HashSet<string>(StringComparer.Ordinal);
        var issues = new List<(int Chain, int Other, string Reason)>();
        var attempted = new HashSet<DimLine>();
        int mergedCount = 0;
        int removedFaces = 0;
        int tiesKept = 0;

        while (SelectNextLineIndex() is int lineIndex)
        {
            DimLine selected = working[lineIndex];
            if (TryMergeSelectedLine(lineIndex))
            {
                attempted.Clear();
                continue;
            }

            (bool lineRemoved, bool removedAny) = RemoveDuplicatesFromSelectedLine(lineIndex);
            if (lineRemoved)
            {
                attempted.Clear();
            }
            else if (removedAny)
            {
                attempted.Clear();
                attempted.Add(working[lineIndex]);
            }
            else
            {
                attempted.Add(selected);
            }
        }

        var kept = new List<DimLine>(working.Count);
        int droppedShort = 0;
        int droppedAuxiliary = 0;
        foreach (DimLine line in working)
        {
            if (originalLengthByTraceId.TryGetValue(line.TraceId, out double originalLengthFt)
                && ReferenceLedger.IsShortenedBelowMinimum(originalLengthFt, line.Length))
            {
                droppedShort++;
                DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{line.TraceId} dropped: shortened line below minimum length");
                continue;
            }

            List<PlanLineDimensioner.PickedFace> faces = context.FacesOf(line);
            if (hasOnlyAuxiliaryFaces(faces))
            {
                droppedAuxiliary++;
                DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{line.TraceId} dropped: only Auxiliary faces left ({faces.Count} refs)");
                continue;
            }

            kept.Add(line);
        }

        List<DimLine> refreshed = kept.Count > 0 ? context.Scoring.RefreshCrowding(kept) : kept;
        ChainFact[] originalArray = [.. originalFacts];
        ChainFact[] retainedFacts = [.. refreshed.Select(line => GetFactAndOrder(line).Fact).OfType<ChainFact>()];
        PlanVerification.Measurements rawAudit = PlanVerification.VerifyMeasurements(originalArray, retainedFacts, unread: 0);
        PlanVerification.Measurements audit = FilterExcused(rawAudit, excused);

        int requiredBefore = PlanCoverage.CollectMeasuredPairs(originalArray).Count;
        int requiredAfter = PlanCoverage.CollectMeasuredPairs(retainedFacts).Count;
        string summary = $"Segments: merged {mergedCount}, removed faces {removedFaces}, pieces {refreshed.Count}, dropped Auxiliary-only {droppedAuxiliary}, dropped short {droppedShort}, unresolved {issues.Count}; before13 required {requiredBefore}, retained {requiredAfter}, exact changed {audit.ExactLost.Length}, lost {audit.Lost.Length}; ties kept {tiesKept}.";
        DimLineJournal.LogStageMessage(DimLineStyles.References, summary);

        if (issues.Count > 0)
        {
            string details = string.Join(Environment.NewLine, issues.Select(issue => $"#{issue.Chain}/#{issue.Other}: {issue.Reason}"));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(UnifiedDuplicateMerge), summary + Environment.NewLine + details, null);
        }

        if (audit.MustRollback)
        {
            string details = string.Join(Environment.NewLine, audit.Lost.Select(measure => PlanCoverage.DescribeLostMeasure(measure, originalArray, retainedFacts)));
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Error, nameof(UnifiedDuplicateMerge), "Segments: required measurements lost before placement:" + Environment.NewLine + details, null);
            throw new InvalidOperationException($"Удаление дублей граней потеряло измерение {audit.Lost[0]}. Изменения вида отменены.");
        }

        return RunLines.FromLines(refreshed);

        (ChainFact? Fact, int[] Order) GetFactAndOrder(DimLine line)
        {
            if (!factCache.TryGetValue(line, out (ChainFact? Fact, int[] Order) cached))
            {
                ChainFact? fact = DimensionChainRequests.CreateRetainedChainFact(context, line, context.ReferencesOf(line));
                int[] order = fact is null
                    ? []
                    : [.. Enumerable.Range(0, fact.Witnesses.Count).OrderBy(k => fact.Witnesses[k].AlongMm)];
                cached = (fact, order);
                factCache[line] = cached;
            }

            return cached;
        }

        void LogOnce(string message)
        {
            if (ledgerRows.Add(message))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.References, message);
            }
        }

        int? SelectNextLineIndex()
        {
            int bestIndex = -1;
            double bestScore = double.PositiveInfinity;
            for (int i = 0; i < working.Count; i++)
            {
                DimLine candidate = working[i];
                if (attempted.Contains(candidate) || candidate.Score is not DimLineScore score)
                {
                    continue;
                }

                if (score.Total > averageScore && score.Total > DimensionThresholds.MergeLineMinScore)
                {
                    continue;
                }

                if (bestIndex < 0 || score.Total < bestScore)
                {
                    bestIndex = i;
                    bestScore = score.Total;
                }
            }

            return bestIndex >= 0 ? bestIndex : null;
        }

        bool TryMergeSelectedLine(int lineIndex)
        {
            DimLine line = working[lineIndex];
            if (line.Weight == BoundaryWeight.Invisible)
            {
                return false;
            }

            (ChainFact? fact, _) = GetFactAndOrder(line);
            if (fact is null || fact.Witnesses.Count < 2)
            {
                return false;
            }

            PreparedDimensionReferences refs = context.ReferencesOf(line);
            var faceIndices = new List<int>(fact.Witnesses.Count);
            for (int k = 0; k < fact.Witnesses.Count; k++)
            {
                if (refs.Faces[k].Host != WitnessHost.Grid)
                {
                    faceIndices.Add(k);
                }
            }

            faceIndices.Sort((left, right) =>
            {
                int rank = ReferenceLedger.FacePriority(fact, left).CompareTo(ReferenceLedger.FacePriority(fact, right));
                if (rank != 0)
                {
                    return rank;
                }

                int weight = fact.Witnesses[left].ElementWeight.CompareTo(fact.Witnesses[right].ElementWeight);
                return weight != 0 ? weight : fact.Witnesses[left].AlongMm.CompareTo(fact.Witnesses[right].AlongMm);
            });

            foreach (int k in faceIndices)
            {
                XYZ faceCenter = VectorHelper.CalculateCentroid(refs.Faces[k].Corners);
                if (TryMergeAtCenter(faceCenter))
                {
                    return true;
                }
            }

            if (line.RemovedReferenceKeys.Count > 0)
            {
                HashSet<string> retained = [.. refs.Faces.Select(static face => face.StableKey)];
                foreach (PlanLineDimensioner.PickedFace removedFace in context.Faces.Resolve(line.RemovedReferenceKeys))
                {
                    if (removedFace.Host == WitnessHost.Grid || retained.Contains(removedFace.StableKey))
                    {
                        continue;
                    }

                    XYZ faceCenter = VectorHelper.CalculateCentroid(removedFace.Corners);
                    if (TryMergeAtCenter(faceCenter))
                    {
                        return true;
                    }
                }
            }

            return false;

            bool TryMergeAtCenter(XYZ faceCenter)
            {
                if (!SharedFaceMerger.TryMergeLineAtFace(mergeCache, working, lineIndex, faceCenter, DimLineStyles.References))
                {
                    return false;
                }

                DimLine joined = working[^1];
                originalLengthByTraceId[joined.TraceId] = joined.Length;
                foreach (string key in joined.ReferenceKeys)
                {
                    if (keptAsWinner.Any(entry => entry.StableKey == key))
                    {
                        keptAsWinner.Add((joined.TraceId, key));
                    }
                }

                mergedCount++;
                return true;
            }
        }

        (bool LineRemoved, bool RemovedAny) RemoveDuplicatesFromSelectedLine(int lineIndex)
        {
            bool removedAny = false;
            while (true)
            {
                var facts = new ChainFact[working.Count];
                var orders = new int[working.Count][];
                var valid = new bool[working.Count];
                for (int i = 0; i < working.Count; i++)
                {
                    (ChainFact? fact, int[] order) = GetFactAndOrder(working[i]);
                    if (fact is not null && fact.Witnesses.Count >= 2)
                    {
                        facts[i] = fact;
                        orders[i] = order;
                        valid[i] = true;
                    }
                }

                if (!valid[lineIndex])
                {
                    return (false, removedAny);
                }

                ChainFact lineFact = facts[lineIndex];
                int[] lineOrder = orders[lineIndex];
                DimLine line = working[lineIndex];
                List<int> faceOrder = [.. Enumerable.Range(0, lineFact.Witnesses.Count)];
                faceOrder.Sort((left, right) =>
                {
                    int rank = ReferenceLedger.FacePriority(lineFact, right).CompareTo(ReferenceLedger.FacePriority(lineFact, left));
                    if (rank != 0)
                    {
                        return rank;
                    }

                    int weight = lineFact.Witnesses[right].ElementWeight.CompareTo(lineFact.Witnesses[left].ElementWeight);
                    return weight != 0 ? weight : lineFact.Witnesses[left].AlongMm.CompareTo(lineFact.Witnesses[right].AlongMm);
                });

                bool removedThisPass = false;
                foreach (int a in faceOrder)
                {
                    WitnessFact loserFact = lineFact.Witnesses[a];
                    if (blocked.Contains((line.TraceId, loserFact.ReferenceKey)))
                    {
                        continue;
                    }

                    bool fromStart = lineOrder[0] == a;
                    if (lineFact.Witnesses.Count == 2)
                    {
                        int survivingWitness = lineOrder[fromStart ? 1 : 0];
                        if (keptAsWinner.Contains((line.TraceId, lineFact.Witnesses[survivingWitness].ReferenceKey)))
                        {
                            continue;
                        }
                    }

                    var winners = new List<WinnerMatch>();
                    for (int j = 0; j < working.Count; j++)
                    {
                        if (j == lineIndex || !valid[j] || !ReferenceLedger.AreComparableChains(lineFact, facts[j]))
                        {
                            continue;
                        }

                        int b = DimensionAnalysis.FindDuplicateIndex(lineFact, a, facts[j]);
                        if (b < 0 || blocked.Contains((working[j].TraceId, facts[j].Witnesses[b].ReferenceKey)))
                        {
                            continue;
                        }

                        if (lineFact.Score is null || facts[j].Score is null)
                        {
                            issues.Add((line.TraceId, working[j].TraceId, $"#{line.TraceId} {ReferenceLedger.FormatWitness(loserFact)}: line score unavailable"));
                            blocked.Add((line.TraceId, loserFact.ReferenceKey));
                            blocked.Add((working[j].TraceId, facts[j].Witnesses[b].ReferenceKey));
                            continue;
                        }

                        int priority = ReferenceLedger.CompareWitnessPriority(lineFact, a, facts[j], b);
                        if (priority == 0)
                        {
                            tiesKept++;
                            LogOnce($"face {ReferenceLedger.FormatWitness(loserFact)} kept on #{line.TraceId}: tie with #{working[j].TraceId} {ReferenceLedger.FormatWitness(facts[j].Witnesses[b])}");
                            continue;
                        }

                        if (priority > 0)
                        {
                            continue;
                        }

                        WitnessFact winnerFact = facts[j].Witnesses[b];
                        bool isStart = fromStart;
                        bool isEnd = lineOrder[^1] == a;
                        bool hasUniqueConnector = (isStart || !isEnd)
                            && ReferenceLedger.IsUniqueConnectorSegment(facts, lineIndex, a, true, LogOnce, lineOrder)
                            || (isEnd || !isStart)
                            && ReferenceLedger.IsUniqueConnectorSegment(facts, lineIndex, a, false, LogOnce, lineOrder);
                        if (ReferenceLedger.IsUniquePriorityHost(loserFact, winnerFact) || hasUniqueConnector)
                        {
                            continue;
                        }

                        winners.Add(new WinnerMatch(j, b, -priority, winnerFact.ReferenceKey));
                    }

                    if (winners.Count == 0)
                    {
                        continue;
                    }

                    winners.Sort(static (left, right) =>
                    {
                        int p = right.Priority.CompareTo(left.Priority);
                        return p != 0 ? p : string.CompareOrdinal(left.WinnerKey, right.WinnerKey);
                    });

                    WinnerMatch winner = winners[0];
                    DimLine winnerLine = working[winner.WinnerIndex];
                    WitnessFact keptWitness = facts[winner.WinnerIndex].Witnesses[winner.WinnerWitness];

                    if (lineFact.Witnesses.Count <= 2)
                    {
                        RecordExcused(lineFact, a);
                        keptAsWinner.Add((winnerLine.TraceId, keptWitness.ReferenceKey));
                        DimLineJournal.LogStageMessage(DimLineStyles.References,
                            $"face {ReferenceLedger.FormatWitness(loserFact)} removed from #{line.TraceId}, kept on #{winnerLine.TraceId}");
                        DimLineJournal.LogStageMessage(DimLineStyles.References,
                            $"#{line.TraceId} no pieces left: witnesses {lineFact.Witnesses.Count - 1}");
                        working.RemoveAt(lineIndex);
                        removedFaces++;
                        return (true, true);
                    }

                    if (BuildTrimmedLine(context, line, lineFact, a, working, lineIndex) is not DimLine trimmed)
                    {
                        blocked.Add((line.TraceId, loserFact.ReferenceKey));
                        continue;
                    }

                    if (originalLengthByTraceId.TryGetValue(line.TraceId, out double origLen)
                        && ReferenceLedger.IsShortenedBelowMinimum(origLen, trimmed.Length)
                        && GetFactAndOrder(trimmed).Fact is ChainFact trimmedFact
                        && HasNonDuplicateWitness(trimmedFact, facts, working, lineIndex))
                    {
                        blocked.Add((line.TraceId, loserFact.ReferenceKey));
                        issues.Add((line.TraceId, winnerLine.TraceId,
                            $"#{line.TraceId} {ReferenceLedger.FormatWitness(loserFact)}: shortened line would drop its other faces"));
                        continue;
                    }

                    RecordExcused(lineFact, a);
                    keptAsWinner.Add((winnerLine.TraceId, keptWitness.ReferenceKey));
                    originalLengthByTraceId[trimmed.TraceId] = originalLengthByTraceId.TryGetValue(line.TraceId, out double orig) ? orig : line.Length;
                    DimLineJournal.LogStageMessage(DimLineStyles.References,
                        $"face {ReferenceLedger.FormatWitness(loserFact)} removed from #{line.TraceId}, kept on #{winnerLine.TraceId}");
                    working[lineIndex] = trimmed;
                    removedFaces++;
                    removedAny = true;
                    removedThisPass = true;
                    break;
                }

                if (!removedThisPass)
                {
                    return (false, removedAny);
                }
            }
        }

        void RecordExcused(ChainFact chain, int removedIndex)
        {
            WitnessFact removed = chain.Witnesses[removedIndex];
            for (int k = 0; k < chain.Witnesses.Count; k++)
            {
                if (k == removedIndex)
                {
                    continue;
                }

                WitnessFact other = chain.Witnesses[k];
                excused.Add((MeasureKey(removed), MeasureKey(other)));
                excused.Add((MeasureKey(other), MeasureKey(removed)));
            }
        }
    }

    private static DimLine? BuildTrimmedLine(
        DimensionRunContext context,
        DimLine source,
        ChainFact fact,
        int removedWitnessIndex,
        IReadOnlyList<DimLine> working,
        int sourceIndex)
    {
        PreparedDimensionReferences refs = context.ReferencesOf(source);
        int[] keptIndices = [.. Enumerable.Range(0, fact.Witnesses.Count).Where(i => i != removedWitnessIndex)];
        var request = new DimensionPlacementRequest(
            context.Run.CreateLine(source)!,
            context.Run.GetDimensionType(source.Direction),
            new(source.Direction, source.ShiftNormal),
            source,
            refs);
        if (request.Line is null)
        {
            return null;
        }

        using (request.Line)
        {
            if (DimensionChainRequests.PrepareRetainedSource(request, fact, keptIndices) is not DimLine trimmed)
            {
                return null;
            }

            List<PlanLineDimensioner.PickedFace> keptFaces = [.. keptIndices.Select(i => refs.Faces[i])];
            string removedKey = refs.Faces[removedWitnessIndex].StableKey;
            DimLine[] neighbours = [.. working.Where((_, i) => i != sourceIndex)];
            DimLine scored = DimensionChainRequests.ScoreRetainedSource(context, trimmed, keptFaces, neighbours);
            return scored with
            {
                ReferenceKeys = [.. keptFaces.Select(static face => face.StableKey)],
                RemovedReferenceKeys = [.. source.RemovedReferenceKeys.Union([removedKey], StringComparer.Ordinal)],
                ReferenceMiss = refs.Miss,
            };
        }
    }

    private static bool HasNonDuplicateWitness(ChainFact trimmedFact, ChainFact[] facts, IReadOnlyList<DimLine> working, int ownIndex)
    {
        for (int k = 0; k < trimmedFact.Witnesses.Count; k++)
        {
            bool hasDuplicate = false;
            for (int j = 0; j < working.Count; j++)
            {
                if (j != ownIndex && facts[j] is not null
                    && ReferenceLedger.AreComparableChains(trimmedFact, facts[j])
                    && DimensionAnalysis.FindDuplicateIndex(trimmedFact, k, facts[j]) >= 0)
                {
                    hasDuplicate = true;
                    break;
                }
            }

            if (!hasDuplicate)
            {
                return true;
            }
        }

        return false;
    }

    private static (long, long) MeasureKey(WitnessFact witness) => (witness.HostId, (long)Math.Round(witness.AlongMm));

    private static PlanVerification.Measurements FilterExcused(
        PlanVerification.Measurements measurements,
        HashSet<((long, long), (long, long))> excused)
    {
        bool Kept(PlanMeasure measure) => !excused.Contains(((measure.HostA, measure.AlongA), (measure.HostB, measure.AlongB)));
        return measurements with { Lost = [.. measurements.Lost.Where(Kept)], ExactLost = [.. measurements.ExactLost.Where(Kept)] };
    }
}
