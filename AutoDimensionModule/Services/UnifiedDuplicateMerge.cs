using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class UnifiedDuplicateMerge
{
    private readonly record struct WinnerMatch(
        int WinnerIndex,
        double Margin,
        string WinnerKey);

    private readonly record struct CarriedPartner(int TraceId, string WitnessKey, bool RequireAdjacentHost);

    // The line being cleaned and the facts of all working lines in one pass; a null fact marks a line without a witness pair.
    private readonly record struct RemovalPass(
        int LineIndex,
        DimLine Line,
        ChainFact Fact,
        int[] Order,
        ChainFact?[] Facts,
        Dictionary<int, WinnerMatch> MatchesByWitness,
        Dictionary<string, CarriedPartner> Carry);

    private enum Removal
    {
        None,
        Face,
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
        int removedWitnessIndex,
        IReadOnlyList<DimLine> working,
        int sourceIndex)
    {
        using Line? geometry = context.Run.CreateLine(source);
        if (geometry is null)
        {
            return null;
        }

        int[] keptIndices = [.. Enumerable.Range(0, fact.Witnesses.Count).Where(i => i != removedWitnessIndex)];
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
        private readonly List<ChainFact> _originalFacts;
        private readonly double _averageScore;
        private readonly HashSet<(int TraceId, string StableKey)> _blocked = [];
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

        // Greedy loop: merge the weakest line with a higher-score partner first, otherwise remove its repeated faces.
        internal void MergeAndRemoveDuplicates()
        {
            while (SelectNextLineIndex() is int lineIndex)
            {
                DimLine selected = _working[lineIndex];
                if (SharedFaceMerger.TryMergeLine(_mergeCache, _working, lineIndex, DimLineStyles.References))
                {
                    _mergedCount++;
                    _attempted.Clear();
                    continue;
                }

                (bool lineRemoved, bool removedAny) = RemoveDuplicatesFromSelectedLine(lineIndex);
                if (lineRemoved)
                {
                    _attempted.Clear();
                }
                else if (removedAny)
                {
                    _attempted.Clear();
                    _attempted.Add(_working[lineIndex]);
                }
                else
                {
                    _attempted.Add(selected);
                }
            }
        }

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
                ChainFact? fact = DimensionChainRequests.CreateRetainedChainFact(_context, line, _context.ReferencesOf(line));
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
                if (_attempted.Contains(candidate) || candidate.Score is not DimLineScore score)
                {
                    continue;
                }

                if (score.Total > _averageScore && score.Total > DimensionThresholds.MergeLineMinScore)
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

        // Removes one face per pass until the line is gone or nothing more can be removed.
        private (bool LineRemoved, bool RemovedAny) RemoveDuplicatesFromSelectedLine(int lineIndex)
        {
            bool removedAny = false;
            var carry = new Dictionary<string, CarriedPartner>(StringComparer.Ordinal);
            while (true)
            {
                switch (RemoveNextDuplicate(lineIndex, carry))
                {
                    case Removal.Line:
                        return (true, true);
                    case Removal.Face:
                        removedAny = true;
                        break;
                    default:
                        return (false, removedAny);
                }
            }
        }

        // Faces are tried from End to Corner.
        private Removal RemoveNextDuplicate(int lineIndex, Dictionary<string, CarriedPartner> carry)
        {
            (ChainFact?[] facts, int[][] orders) = ReadWitnessPairFacts();
            if (facts[lineIndex] is not ChainFact lineFact)
            {
                return Removal.None;
            }

            DimLine line = _working[lineIndex];
            int[] lineOrder = orders[lineIndex];
            Dictionary<int, WinnerMatch> matches = BuildWinnerMatches(lineIndex, lineOrder, facts, orders, carry);
            var pass = new RemovalPass(lineIndex, line, lineFact, lineOrder, facts, matches, carry);

            List<int> faceOrder = [.. Enumerable.Range(0, lineFact.Witnesses.Count)];
            faceOrder.Sort((left, right) =>
            {
                int rank = FaceKeepRules.FacePriority(lineFact, right).CompareTo(FaceKeepRules.FacePriority(lineFact, left));
                if (rank != 0)
                {
                    return rank;
                }

                bool leftEnd = pass.Order[0] == left || pass.Order[^1] == left;
                bool rightEnd = pass.Order[0] == right || pass.Order[^1] == right;
                if (leftEnd != rightEnd)
                {
                    return leftEnd ? -1 : 1;
                }

                return lineFact.Witnesses[left].AlongMm.CompareTo(lineFact.Witnesses[right].AlongMm);
            });

            foreach (int a in faceOrder)
            {
                Removal removal = TryRemoveFace(pass, a);
                if (removal != Removal.None)
                {
                    return removal;
                }
            }

            return Removal.None;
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

        private Dictionary<int, WinnerMatch> BuildWinnerMatches(
            int lineIndex,
            int[] lineOrder,
            ChainFact?[] facts,
            int[][] orders,
            Dictionary<string, CarriedPartner> carry)
        {
            ChainFact lineFact = facts[lineIndex]!;
            var matchesByWitness = new Dictionary<int, WinnerMatch>();
            int[] orderPosByWitness = new int[lineFact.Witnesses.Count];
            for (int pos = 0; pos < lineOrder.Length; pos++)
            {
                orderPosByWitness[lineOrder[pos]] = pos;
            }

            for (int j = 0; j < _working.Count; j++)
            {
                if (j == lineIndex || facts[j] is not ChainFact otherFact || !FaceKeepRules.AreComparableChains(lineFact, otherFact))
                {
                    continue;
                }

                CollectSegmentWinnersForPartner(lineIndex, lineOrder, orderPosByWitness, facts, j, orders[j], carry, matchesByWitness);
            }

            AddCarriedMatches(lineIndex, lineFact, lineOrder, facts, carry, matchesByWitness);
            return matchesByWitness;
        }

        private void CollectSegmentWinnersForPartner(
            int lineIndex,
            int[] lineOrder,
            int[] orderPosByWitness,
            ChainFact?[] facts,
            int partnerIndex,
            int[] partnerOrder,
            Dictionary<string, CarriedPartner> carry,
            Dictionary<int, WinnerMatch> matchesByWitness)
        {
            ChainFact lineFact = facts[lineIndex]!;
            ChainFact otherFact = facts[partnerIndex]!;
            int otherId = _working[partnerIndex].TraceId;

            foreach (FaceKeepRules.SegmentMatch segMatch in FaceKeepRules.CollectDuplicateSegmentMatches(lineFact, lineOrder, otherFact, partnerOrder))
            {
                int w = segMatch.LineWitness;
                int b = segMatch.OtherWitness;
                WitnessFact loserFact = lineFact.Witnesses[w];
                WitnessFact winnerFact = otherFact.Witnesses[b];
                if (lineFact.Score is null || otherFact.Score is null)
                {
                    _issues.Add((lineFact.TraceId, otherId, $"#{lineFact.TraceId} {FaceKeepRules.FormatWitness(loserFact)}: line score unavailable"));
                    _blocked.Add((lineFact.TraceId, loserFact.ReferenceKey));
                    _blocked.Add((otherId, winnerFact.ReferenceKey));
                    continue;
                }

                if (_blocked.Contains((otherId, winnerFact.ReferenceKey)))
                {
                    continue;
                }

                int priority = FaceKeepRules.CompareWitnessPriority(lineFact, w, otherFact, b);
                if (priority == 0)
                {
                    _tiesKept++;
                    LogOnce($"face {FaceKeepRules.FormatWitness(loserFact)} kept on #{lineFact.TraceId}: tie with #{otherId} {FaceKeepRules.FormatWitness(winnerFact)}");
                    continue;
                }

                if (priority > 0)
                {
                    continue;
                }

                double margin = FaceKeepRules.WitnessScore(otherFact, b) - FaceKeepRules.WitnessScore(lineFact, w);
                AddMatch(matchesByWitness, w, new WinnerMatch(partnerIndex, margin, winnerFact.ReferenceKey));
                if (segMatch.IsIntermediate)
                {
                    RecordCarry(carry, loserFact.ReferenceKey, otherId, winnerFact.ReferenceKey, requireAdjacentHost: false);
                    continue;
                }

                RecordCarry(carry, loserFact.ReferenceKey, otherId, winnerFact.ReferenceKey, requireAdjacentHost: true);

                // Не каскадируем удаление толщины элемента, если сама совпавшая грань защищена от снятия.
                if (loserFact.HostId == 0
                    || _blocked.Contains((lineFact.TraceId, loserFact.ReferenceKey))
                    || FaceKeepRules.HasProtectedConnectorIncident(facts, lineIndex, w, lineOrder))
                {
                    continue;
                }

                AddAdjacentElementThicknessMatches(
                    lineFact, lineOrder, orderPosByWitness[w], loserFact.HostId, partnerIndex, otherFact, b, matchesByWitness);
            }
        }

        private static void RecordCarry(
            Dictionary<string, CarriedPartner> carry,
            string key,
            int traceId,
            string witnessKey,
            bool requireAdjacentHost)
        {
            if (!carry.TryGetValue(key, out CarriedPartner existing) || (existing.RequireAdjacentHost && !requireAdjacentHost))
            {
                carry[key] = new CarriedPartner(traceId, witnessKey, requireAdjacentHost);
            }
        }

        private static void AddAdjacentElementThicknessMatches(
            ChainFact sourceFact,
            int[] sourceOrder,
            int sourcePos,
            long hostId,
            int partnerIndex,
            ChainFact partnerFact,
            int partnerWitnessIndex,
            Dictionary<int, WinnerMatch> matchesByWitness)
        {
            WitnessFact partnerWitness = partnerFact.Witnesses[partnerWitnessIndex];
            foreach (int adjWitness in AdjacentSameHostCrossOrEnd(sourceFact, sourceOrder, sourcePos, hostId))
            {
                if (FaceKeepRules.CompareWitnessPriority(sourceFact, adjWitness, partnerFact, partnerWitnessIndex) < 0)
                {
                    double margin = FaceKeepRules.WitnessScore(partnerFact, partnerWitnessIndex)
                        - FaceKeepRules.WitnessScore(sourceFact, adjWitness);
                    AddMatch(matchesByWitness, adjWitness, new WinnerMatch(partnerIndex, margin, partnerWitness.ReferenceKey));
                }
            }
        }

        private void AddCarriedMatches(
            int lineIndex,
            ChainFact sourceFact,
            int[] sourceOrder,
            ChainFact?[] allFacts,
            Dictionary<string, CarriedPartner> carried,
            Dictionary<int, WinnerMatch> matchesByWitness)
        {
            if (carried.Count == 0 || sourceFact.Score is null)
            {
                return;
            }

            for (int pos = 0; pos < sourceOrder.Length; pos++)
            {
                int w = sourceOrder[pos];
                if (matchesByWitness.ContainsKey(w))
                {
                    continue;
                }

                WitnessFact witness = sourceFact.Witnesses[w];
                if (!carried.TryGetValue(witness.ReferenceKey, out CarriedPartner partner))
                {
                    continue;
                }

                if (partner.RequireAdjacentHost && !AdjacentSameHostCrossOrEnd(sourceFact, sourceOrder, pos, witness.HostId).Any())
                {
                    continue;
                }

                int partnerIndex = _working.FindIndex(line => line.TraceId == partner.TraceId);
                if (partnerIndex < 0
                    || partnerIndex == lineIndex
                    || allFacts[partnerIndex] is not ChainFact partnerFact
                    || partnerFact.Score is null)
                {
                    continue;
                }

                int b = FindWitnessByKey(partnerFact, partner.WitnessKey);
                if (b < 0 || _blocked.Contains((partner.TraceId, partner.WitnessKey)))
                {
                    continue;
                }

                if (FaceKeepRules.CompareWitnessPriority(sourceFact, w, partnerFact, b) < 0)
                {
                    double margin = FaceKeepRules.WitnessScore(partnerFact, b) - FaceKeepRules.WitnessScore(sourceFact, w);
                    AddMatch(matchesByWitness, w, new WinnerMatch(partnerIndex, margin, partner.WitnessKey));
                }
            }

            static int FindWitnessByKey(ChainFact fact, string key)
            {
                for (int k = 0; k < fact.Witnesses.Count; k++)
                {
                    if (string.Equals(fact.Witnesses[k].ReferenceKey, key, StringComparison.Ordinal))
                    {
                        return k;
                    }
                }

                return -1;
            }
        }

        private static void AddMatch(Dictionary<int, WinnerMatch> matchesByWitness, int witnessIndex, WinnerMatch match)
        {
            if (!matchesByWitness.TryGetValue(witnessIndex, out WinnerMatch existing)
                || match.Margin > existing.Margin
                || (match.Margin == existing.Margin && string.CompareOrdinal(match.WinnerKey, existing.WinnerKey) < 0))
            {
                matchesByWitness[witnessIndex] = match;
            }
        }

        private static IEnumerable<int> AdjacentSameHostCrossOrEnd(ChainFact fact, int[] order, int pos, long hostId)
        {
            if (hostId == 0)
            {
                yield break;
            }

            for (int delta = -1; delta <= 1; delta += 2)
            {
                int adjPos = pos + delta;
                if (adjPos < 0 || adjPos >= order.Length)
                {
                    continue;
                }

                int adjWitness = order[adjPos];
                if (fact.Witnesses[adjWitness].HostId == hostId
                    && FaceKeepRules.FacePriority(fact, adjWitness) is FaceKeepRules.FaceRank.Cross or FaceKeepRules.FaceRank.End)
                {
                    yield return adjWitness;
                }
            }
        }

        private Removal TryRemoveFace(RemovalPass pass, int a)
        {
            string loserKey = pass.Fact.Witnesses[a].ReferenceKey;
            if (_blocked.Contains((pass.Line.TraceId, loserKey))
                || !pass.MatchesByWitness.TryGetValue(a, out WinnerMatch winner)
                || FaceKeepRules.HasProtectedConnectorIncident(pass.Facts, pass.LineIndex, a, pass.Order, LogOnce))
            {
                return Removal.None;
            }

            if (pass.Fact.Witnesses.Count <= 2)
            {
                RemoveLine(pass, a, winner);
                return Removal.Line;
            }

            return TryTrimLine(pass, a, winner);
        }

        private void RemoveLine(RemovalPass pass, int a, WinnerMatch winner)
        {
            AcceptRemoval(pass, a, winner);
            DimLineJournal.LogStageMessage(DimLineStyles.References,
                $"#{pass.Line.TraceId} no pieces left: witnesses {pass.Fact.Witnesses.Count - 1}");
            _working.RemoveAt(pass.LineIndex);
        }

        // A refused trim blocks the face, so later passes do not try it again.
        // If only segments <= 300 mm remain after removing a face, the entire line is dropped immediately.
        private Removal TryTrimLine(RemovalPass pass, int a, WinnerMatch winner)
        {
            DimLine line = pass.Line;
            WitnessFact loserFact = pass.Fact.Witnesses[a];
            if (BuildTrimmedLine(_context, line, pass.Fact, a, _working, pass.LineIndex) is not DimLine trimmed)
            {
                _blocked.Add((line.TraceId, loserFact.ReferenceKey));
                return Removal.None;
            }

            (ChainFact? trimmedFact, int[] trimmedOrder) = GetFactAndOrder(trimmed);
            if (trimmedFact is null || FaceKeepRules.HasOnlyShortSegments(trimmedFact, trimmedOrder))
            {
                AcceptRemoval(pass, a, winner);
                RecordExcusedAll(pass.Fact);
                _droppedShort++;
                DimLineJournal.LogStageMessage(DimLineStyles.References,
                    $"#{line.TraceId} dropped: only segments <= {DimensionThresholds.RetainedMaxShortSegmentMm:0} mm left");
                _working.RemoveAt(pass.LineIndex);
                return Removal.Line;
            }

            RecordCascadedThicknessFaces(pass, a, winner);
            AcceptRemoval(pass, a, winner);
            _working[pass.LineIndex] = trimmed;
            return Removal.Face;
        }

        // Когда внутренняя совпавшая грань элемента снимается, вторая грань этого же элемента (Cross/End) переносится
        // для удаления на следующем проходе, чтобы не остаться осиротевшей.
        private void RecordCascadedThicknessFaces(RemovalPass pass, int removedWitness, WinnerMatch winner)
        {
            long hostId = pass.Fact.Witnesses[removedWitness].HostId;
            int pos = Array.IndexOf(pass.Order, removedWitness);
            if (hostId == 0 || pos <= 0 || pos >= pass.Order.Length - 1)
            {
                return;
            }

            int winnerTraceId = _working[winner.WinnerIndex].TraceId;
            foreach (int adjWitness in AdjacentSameHostCrossOrEnd(pass.Fact, pass.Order, pos, hostId))
            {
                RecordCarry(pass.Carry, pass.Fact.Witnesses[adjWitness].ReferenceKey, winnerTraceId, winner.WinnerKey, requireAdjacentHost: false);
            }
        }

        // Call before changing the working lines: the winner is addressed by its index.
        private void AcceptRemoval(RemovalPass pass, int a, WinnerMatch winner)
        {
            DimLine winnerLine = _working[winner.WinnerIndex];
            RecordExcused(pass.Fact, a);
            DimLineJournal.LogStageMessage(DimLineStyles.References,
                $"face {FaceKeepRules.FormatWitness(pass.Fact.Witnesses[a])} removed from #{pass.Line.TraceId}, kept on #{winnerLine.TraceId}");
            _removedFaces++;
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
