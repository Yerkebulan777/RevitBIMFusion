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

    // The line being cleaned and the facts of all working lines in one pass; a null fact marks a line without a witness pair.
    private readonly record struct RemovalPass(int LineIndex, DimLine Line, ChainFact Fact, int[] Order, ChainFact[] Facts);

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
                    && FaceKeepRules.AreComparableChains(trimmedFact, facts[j])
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

    // State of one stage-12 run: the working lines and what earlier merges and removals have decided.
    private sealed class MergeRun
    {
        private readonly DimensionRunContext _context;
        private readonly SharedFaceMerger.MergeCache _mergeCache;
        private readonly List<DimLine> _working;
        private readonly Dictionary<DimLine, (ChainFact? Fact, int[] Order)> _factCache = [];
        private readonly List<ChainFact> _originalFacts;
        private readonly Dictionary<int, double> _originalLengthByTraceId;
        private readonly double _averageScore;
        private readonly HashSet<(int TraceId, string StableKey)> _keptAsWinner = [];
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
            _originalLengthByTraceId = new Dictionary<int, double>(_working.Count);
            double scoreSum = 0;
            int scoredCount = 0;
            foreach (DimLine line in _working)
            {
                _originalLengthByTraceId[line.TraceId] = line.Length;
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

            _averageScore = scoredCount > 0 ? scoreSum / scoredCount : 0;
        }

        // Greedy loop: merge the weakest line at a shared face, otherwise remove its repeated faces.
        internal void MergeAndRemoveDuplicates()
        {
            while (SelectNextLineIndex() is int lineIndex)
            {
                DimLine selected = _working[lineIndex];
                if (TryMergeSelectedLine(lineIndex))
                {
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
            ChainFact[] retainedFacts = [.. refreshed.Select(line => GetFactAndOrder(line).Fact).OfType<ChainFact>()];
            PlanVerification.Measurements rawAudit = PlanVerification.VerifyMeasurements(originalArray, retainedFacts, unread: 0);
            PlanVerification.Measurements audit = FilterExcused(rawAudit, _excused);

            int requiredBefore = PlanCoverage.CollectMeasuredPairs(originalArray).Count;
            int requiredAfter = PlanCoverage.CollectMeasuredPairs(retainedFacts).Count;
            string summary = $"Segments: merged {_mergedCount}, removed faces {_removedFaces}, pieces {refreshed.Count}, dropped Auxiliary-only {_droppedAuxiliary}, dropped short {_droppedShort}, unresolved {_issues.Count}; before13 required {requiredBefore}, retained {requiredAfter}, exact changed {audit.ExactLost.Length}, lost {audit.Lost.Length}; ties kept {_tiesKept}.";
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
                if (_originalLengthByTraceId.TryGetValue(line.TraceId, out double originalLengthFt)
                    && FaceKeepRules.IsShortenedBelowMinimum(originalLengthFt, line.Length))
                {
                    _droppedShort++;
                    DimLineJournal.LogStageMessage(DimLineStyles.References, $"#{line.TraceId} dropped: shortened line below minimum length");
                    continue;
                }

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

        private bool TryMergeSelectedLine(int lineIndex)
        {
            DimLine line = _working[lineIndex];
            if (line.Weight == BoundaryWeight.Invisible)
            {
                return false;
            }

            (ChainFact? fact, _) = GetFactAndOrder(line);
            if (fact is null || fact.Witnesses.Count < 2)
            {
                return false;
            }

            PreparedDimensionReferences refs = _context.ReferencesOf(line);
            return TryMergeAtOwnFaces(lineIndex, fact, refs) || TryMergeAtRemovedFaces(lineIndex, line, refs);
        }

        // Faces are tried from Corner to End; Grid faces never start a merge.
        private bool TryMergeAtOwnFaces(int lineIndex, ChainFact fact, PreparedDimensionReferences refs)
        {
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
                int rank = FaceKeepRules.FacePriority(fact, left).CompareTo(FaceKeepRules.FacePriority(fact, right));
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
                if (TryMergeAtCenter(lineIndex, faceCenter))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryMergeAtRemovedFaces(int lineIndex, DimLine line, PreparedDimensionReferences refs)
        {
            if (line.RemovedReferenceKeys.Count == 0)
            {
                return false;
            }

            HashSet<string> retained = [.. refs.Faces.Select(static face => face.StableKey)];
            foreach (PlanLineDimensioner.PickedFace removedFace in _context.Faces.Resolve(line.RemovedReferenceKeys))
            {
                if (removedFace.Host == WitnessHost.Grid || retained.Contains(removedFace.StableKey))
                {
                    continue;
                }

                XYZ faceCenter = VectorHelper.CalculateCentroid(removedFace.Corners);
                if (TryMergeAtCenter(lineIndex, faceCenter))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryMergeAtCenter(int lineIndex, XYZ faceCenter)
        {
            if (!SharedFaceMerger.TryMergeLineAtFace(_mergeCache, _working, lineIndex, faceCenter, DimLineStyles.References))
            {
                return false;
            }

            DimLine joined = _working[^1];
            _originalLengthByTraceId[joined.TraceId] = joined.Length;
            foreach (string key in joined.ReferenceKeys)
            {
                if (_keptAsWinner.Any(entry => entry.StableKey == key))
                {
                    _keptAsWinner.Add((joined.TraceId, key));
                }
            }

            _mergedCount++;
            return true;
        }

        // Removes one face per pass until the line is gone or nothing more can be removed.
        private (bool LineRemoved, bool RemovedAny) RemoveDuplicatesFromSelectedLine(int lineIndex)
        {
            bool removedAny = false;
            while (true)
            {
                switch (RemoveNextDuplicate(lineIndex))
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
        private Removal RemoveNextDuplicate(int lineIndex)
        {
            ChainFact[] facts = ReadWitnessPairFacts();
            if (facts[lineIndex] is not ChainFact lineFact)
            {
                return Removal.None;
            }

            DimLine line = _working[lineIndex];
            var pass = new RemovalPass(lineIndex, line, lineFact, GetFactAndOrder(line).Order, facts);
            List<int> faceOrder = [.. Enumerable.Range(0, lineFact.Witnesses.Count)];
            faceOrder.Sort((left, right) =>
            {
                int rank = FaceKeepRules.FacePriority(lineFact, right).CompareTo(FaceKeepRules.FacePriority(lineFact, left));
                if (rank != 0)
                {
                    return rank;
                }

                int weight = lineFact.Witnesses[right].ElementWeight.CompareTo(lineFact.Witnesses[left].ElementWeight);
                return weight != 0 ? weight : lineFact.Witnesses[left].AlongMm.CompareTo(lineFact.Witnesses[right].AlongMm);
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

        private ChainFact[] ReadWitnessPairFacts()
        {
            var facts = new ChainFact[_working.Count];
            for (int i = 0; i < _working.Count; i++)
            {
                ChainFact? fact = GetFactAndOrder(_working[i]).Fact;
                if (fact is not null && fact.Witnesses.Count >= 2)
                {
                    facts[i] = fact;
                }
            }

            return facts;
        }

        private Removal TryRemoveFace(RemovalPass pass, int a)
        {
            string loserKey = pass.Fact.Witnesses[a].ReferenceKey;
            if (_blocked.Contains((pass.Line.TraceId, loserKey))
                || WouldDropKeptWinner(pass, a)
                || FindWinner(pass, a) is not WinnerMatch winner)
            {
                return Removal.None;
            }

            if (pass.Fact.Witnesses.Count <= 2)
            {
                RemoveLine(pass, a, winner);
                return Removal.Line;
            }

            return TryTrimLine(pass, a, winner) ? Removal.Face : Removal.None;
        }

        // Removing a face of a two-face line drops the whole line, including a face already kept here for another chain.
        private bool WouldDropKeptWinner(RemovalPass pass, int a)
        {
            if (pass.Fact.Witnesses.Count != 2)
            {
                return false;
            }

            int survivingWitness = pass.Order[pass.Order[0] == a ? 1 : 0];
            return _keptAsWinner.Contains((pass.Line.TraceId, pass.Fact.Witnesses[survivingWitness].ReferenceKey));
        }

        // Every other line is checked even after a winner is found: each check may log or block a face.
        private WinnerMatch? FindWinner(RemovalPass pass, int a)
        {
            var winners = new List<WinnerMatch>();
            for (int j = 0; j < _working.Count; j++)
            {
                if (MatchWinner(pass, a, j) is WinnerMatch match)
                {
                    winners.Add(match);
                }
            }

            if (winners.Count == 0)
            {
                return null;
            }

            winners.Sort(static (left, right) =>
            {
                int p = right.Priority.CompareTo(left.Priority);
                return p != 0 ? p : string.CompareOrdinal(left.WinnerKey, right.WinnerKey);
            });
            return winners[0];
        }

        // The duplicate of face `a` on line `j`, when that line is the one to keep it.
        private WinnerMatch? MatchWinner(RemovalPass pass, int a, int j)
        {
            ChainFact otherFact = pass.Facts[j];
            if (j == pass.LineIndex || otherFact is null || !FaceKeepRules.AreComparableChains(pass.Fact, otherFact))
            {
                return null;
            }

            int b = DimensionAnalysis.FindDuplicateIndex(pass.Fact, a, otherFact);
            int otherId = _working[j].TraceId;
            if (b < 0 || _blocked.Contains((otherId, otherFact.Witnesses[b].ReferenceKey)))
            {
                return null;
            }

            int lineId = pass.Line.TraceId;
            WitnessFact loserFact = pass.Fact.Witnesses[a];
            WitnessFact winnerFact = otherFact.Witnesses[b];
            if (pass.Fact.Score is null || otherFact.Score is null)
            {
                _issues.Add((lineId, otherId, $"#{lineId} {FaceKeepRules.FormatWitness(loserFact)}: line score unavailable"));
                _blocked.Add((lineId, loserFact.ReferenceKey));
                _blocked.Add((otherId, winnerFact.ReferenceKey));
                return null;
            }

            int priority = FaceKeepRules.CompareWitnessPriority(pass.Fact, a, otherFact, b);
            if (priority == 0)
            {
                _tiesKept++;
                LogOnce($"face {FaceKeepRules.FormatWitness(loserFact)} kept on #{lineId}: tie with #{otherId} {FaceKeepRules.FormatWitness(winnerFact)}");
                return null;
            }

            if (priority > 0)
            {
                return null;
            }

            // Evaluated before the host rule on purpose: the connector check writes its journal row even for a unique host.
            bool hasUniqueConnector = IsOnUniqueConnector(pass, a);
            return FaceKeepRules.IsUniquePriorityHost(loserFact, winnerFact) || hasUniqueConnector
                ? null
                : new WinnerMatch(j, b, -priority, winnerFact.ReferenceKey);
        }

        // An end face is checked towards the inside of the chain, an inner face in both directions.
        private bool IsOnUniqueConnector(RemovalPass pass, int a)
        {
            bool isStart = pass.Order[0] == a;
            bool isEnd = pass.Order[^1] == a;
            return (isStart || !isEnd)
                && FaceKeepRules.IsUniqueConnectorSegment(pass.Facts, pass.LineIndex, a, true, LogOnce, pass.Order)
                || (isEnd || !isStart)
                && FaceKeepRules.IsUniqueConnectorSegment(pass.Facts, pass.LineIndex, a, false, LogOnce, pass.Order);
        }

        private void RemoveLine(RemovalPass pass, int a, WinnerMatch winner)
        {
            AcceptRemoval(pass, a, winner);
            DimLineJournal.LogStageMessage(DimLineStyles.References,
                $"#{pass.Line.TraceId} no pieces left: witnesses {pass.Fact.Witnesses.Count - 1}");
            _working.RemoveAt(pass.LineIndex);
        }

        // A refused trim blocks the face, so later passes do not try it again.
        private bool TryTrimLine(RemovalPass pass, int a, WinnerMatch winner)
        {
            DimLine line = pass.Line;
            WitnessFact loserFact = pass.Fact.Witnesses[a];
            if (BuildTrimmedLine(_context, line, pass.Fact, a, _working, pass.LineIndex) is not DimLine trimmed)
            {
                _blocked.Add((line.TraceId, loserFact.ReferenceKey));
                return false;
            }

            if (_originalLengthByTraceId.TryGetValue(line.TraceId, out double origLen)
                && FaceKeepRules.IsShortenedBelowMinimum(origLen, trimmed.Length)
                && GetFactAndOrder(trimmed).Fact is ChainFact trimmedFact
                && HasNonDuplicateWitness(trimmedFact, pass.Facts, _working, pass.LineIndex))
            {
                _blocked.Add((line.TraceId, loserFact.ReferenceKey));
                _issues.Add((line.TraceId, _working[winner.WinnerIndex].TraceId,
                    $"#{line.TraceId} {FaceKeepRules.FormatWitness(loserFact)}: shortened line would drop its other faces"));
                return false;
            }

            AcceptRemoval(pass, a, winner);
            _originalLengthByTraceId[trimmed.TraceId] = _originalLengthByTraceId.TryGetValue(line.TraceId, out double orig) ? orig : line.Length;
            _working[pass.LineIndex] = trimmed;
            return true;
        }

        // Call before changing the working lines: the winner is addressed by its index.
        private void AcceptRemoval(RemovalPass pass, int a, WinnerMatch winner)
        {
            DimLine winnerLine = _working[winner.WinnerIndex];
            WitnessFact keptWitness = pass.Facts[winner.WinnerIndex].Witnesses[winner.WinnerWitness];
            RecordExcused(pass.Fact, a);
            _keptAsWinner.Add((winnerLine.TraceId, keptWitness.ReferenceKey));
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
    }
}
