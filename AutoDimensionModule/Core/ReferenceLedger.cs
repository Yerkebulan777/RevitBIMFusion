using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Дубли граней соседних цепочек: грань остаётся у цепочки-победителя, у проигравшей её снимают, только если она крайняя (линия укорачивается).
// Не крайняя грань проигравшей остаётся — цепочку не режем. Сегменты (замеры между соседними гранями) в выборе не участвуют.
internal static partial class ReferenceLedger
{
    internal sealed record LedgerPiece(int Chain, int[] References)
    {
        internal DimLine? Source { get; init; }
    }

    internal sealed record SegmentPlan(LedgerPiece[] Pieces, (int Chain, int Other, string Reason)[] Issues, int RemovedFaces)
    {
        internal int QualityEvaluations { get; init; }

        // Крайние грани, снятые с цепочки (индекс в ChainFact.Witnesses): замер до соседней грани теряется осознанно, грань осталась у победителя.
        internal (int Chain, int Witness)[] Removed { get; init; } = [];

        internal (ChainFact[] Retained, PlanVerification.Measurements Measurements) Audit(ChainFact[] original)
        {
            ChainFact[] retained = [.. Pieces.Select(piece => original[piece.Chain] with
            {
                Witnesses = [.. piece.References.Select(index => original[piece.Chain].Witnesses[index])],
            })];
            PlanVerification.Measurements measurements = PlanVerification.VerifyMeasurements(original, retained, unread: 0);
            return (retained, FilterExcusedMeasurements(original, measurements, Removed));
        }

        internal static PlanVerification.Measurements FilterExcusedMeasurements(
            ChainFact[] original,
            PlanVerification.Measurements measurements,
            IEnumerable<(int Chain, int Witness)> removed)
        {
            // Осознанно потерян только замер между снятой гранью и другой гранью той же цепочки; потери других цепочек в той же точке остаются потерями.
            HashSet<((long, long), (long, long))> excused = [];
            foreach ((int chain, int witness) in removed)
            {
                WitnessFact[] witnesses = [.. original[chain].Witnesses];
                for (int i = 0; i < witnesses.Length; i++)
                {
                    if (i != witness)
                    {
                        excused.Add((Key(witnesses[witness]), Key(witnesses[i])));
                        excused.Add((Key(witnesses[i]), Key(witnesses[witness])));
                    }
                }
            }

            bool Kept(PlanMeasure measure) => !excused.Contains(((measure.HostA, measure.AlongA), (measure.HostB, measure.AlongB)));
            return measurements with { Lost = [.. measurements.Lost.Where(Kept)], ExactLost = [.. measurements.ExactLost.Where(Kept)] };

            static (long, long) Key(WitnessFact witness) => (witness.HostId, (long)Math.Round(witness.AlongMm));
        }
    }

    private readonly record struct Face(int Chain, int Witness);

    // Грань проигравшей цепочки, которую снимают с её начала/конца, и грань победителя, которая остаётся.
    private readonly record struct Removal(Face Loser, bool FromStart, Face Winner);

    internal const double TrimTailMm = 100;
    private const double MinimumComparableOverlapMm = 30;

    internal static bool IsShortenedBelowMinimum(double originalLength, double retainedLength)
        => retainedLength < originalLength && UnitManager.FootToMm(retainedLength, 9) < DimensionThresholds.RetainedLineMinLengthMm;

    internal static bool TryCalculateAverageScore(IReadOnlyList<ChainFact> facts, out double averageScore, out bool hasScoreSpread)
    {
        double sum = 0;
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        int count = 0;
        for (int i = 0; i < facts.Count; i++)
        {
            if (facts[i].Score is DimLineScore score)
            {
                double total = score.Total;
                sum += total;
                min = Math.Min(min, total);
                max = Math.Max(max, total);
                count++;
            }
        }

        if (count == 0)
        {
            averageScore = 0;
            hasScoreSpread = false;
            return false;
        }

        averageScore = sum / count;
        hasScoreSpread = min < max;
        return true;
    }

    internal static bool AreComparableChains(ChainFact first, ChainFact second)
        => DimensionAnalysis.AreNeighboringChains(first, second)
            && Math.Min(first.AlongMaxMm, second.AlongMaxMm) - Math.Max(first.AlongMinMm, second.AlongMinMm) > MinimumComparableOverlapMm;

    internal static IReadOnlyList<long> CollectRoomIds(DimLine line)
    {
        var ids = new HashSet<long>();
        for (int i = 0; i < line.Rooms.Count; i++)
        {
            ids.Add(ElementIdHelper.GetRaw(line.Rooms[i].Id));
        }

        for (int i = 0; i < line.EnteredRooms.Count; i++)
        {
            ids.Add(ElementIdHelper.GetRaw(line.EnteredRooms[i].Id));
        }

        return [.. ids];
    }

    // Приоритет грани: вес грани, затем счёт линии со счётом грани, затем направление сдвига; при равенстве решает качество результата (U/C/X/D/M).
    internal static SegmentPlan BuildSegments(IReadOnlyList<ChainFact> chains, Func<IReadOnlyList<LedgerPiece>, DimLine?[]> scorePieces, Func<IReadOnlyList<LedgerPiece>, PlanKey?>? evaluateResult = null, Action<string>? log = null, Func<LedgerPiece, bool>? isDiscarded = null)
    {
        ChainFact[] original = chains as ChainFact[] ?? [.. chains];
        int[][] order = [.. chains.Select(chain => Enumerable.Range(0, chain.Witnesses.Count).OrderBy(i => chain.Witnesses[i].AlongMm).ToArray())];
        int[] start = new int[chains.Count];
        int[] end = [.. order.Select(static indices => indices.Length - 1)];
        var removed = new List<Face>();
        var keptAsWinner = new HashSet<Face>();
        var blocked = new HashSet<Face>();
        var issues = new List<(int Chain, int Other, string Reason)>();
        int qualityEvaluations = 0;
        LedgerPiece[] pieces = BuildPieces();
        ChainFact[] facts = BuildFacts(pieces);
        // Средний счёт считается один раз по первому снимку; раунды сверяют с ним живые счёты линий.
        TryCalculateAverageScore(facts, out double averageScore, out bool hasScoreSpread);
        while (true)
        {
            List<Removal> removals = CollectRemovals(pieces, facts);
            if (removals.Count == 0)
            {
                return Finish(pieces);
            }

            (int Start, int End)[] saved = [.. start.Select((value, i) => (value, end[i]))];
            foreach (Removal removal in removals)
            {
                Apply(removal);
            }

            // Укороченная ниже минимума линия отбрасывается целиком: так нельзя потерять её единственные грани.
            LedgerPiece[] trial = BuildPieces();
            ChainFact[] trialFacts = BuildFacts(trial);
            int[] vetoed = isDiscarded is null
                ? []
                : [.. Enumerable.Range(0, trial.Length)
                    .Where(i => isDiscarded(trial[i]) && Enumerable.Range(0, trialFacts[i].Witnesses.Count).Any(k => !HasDuplicate(trialFacts, i, k)))
                    .Select(i => trial[i].Chain)];
            int appliedCount = 0;
            foreach (Removal removal in removals)
            {
                if (Array.IndexOf(vetoed, removal.Loser.Chain) >= 0)
                {
                    (start[removal.Loser.Chain], end[removal.Loser.Chain]) = saved[removal.Loser.Chain];
                    blocked.Add(removal.Loser);
                    issues.Add((removal.Loser.Chain, removal.Winner.Chain, FormatFace(removal.Loser) + ": shortened line would drop its other faces"));
                }
                else
                {
                    appliedCount++;
                    removed.Add(removal.Loser);
                    keptAsWinner.Remove(removal.Loser);
                    keptAsWinner.Add(removal.Winner);
                    log?.Invoke("face " + FormatWitness(chains[removal.Loser.Chain].Witnesses[removal.Loser.Witness]) + " removed from #" + chains[removal.Loser.Chain].TraceId
                        + ", kept on #" + chains[removal.Winner.Chain].TraceId);
                }
            }

            // Без вета готов пробный снимок; при полном вете откат вернул состояние раунда; иначе снимок строится заново.
            if (vetoed.Length == 0)
            {
                pieces = trial;
                facts = trialFacts;
            }
            else if (appliedCount > 0)
            {
                pieces = BuildPieces();
                facts = BuildFacts(pieces);
            }
        }

        SegmentPlan Finish(LedgerPiece[] pieces) => new(pieces, [.. issues], removed.Count)
        {
            QualityEvaluations = qualityEvaluations,
            Removed = [.. removed.Select(static face => (face.Chain, face.Witness))],
        };

        bool IsBelowAverage(ChainFact fact)
            => !hasScoreSpread || fact.Score is not DimLineScore score || score.Total < averageScore;

        List<Removal> CollectRemovals(LedgerPiece[] pieces, ChainFact[] facts)
        {
            var candidates = new List<Removal>();
            var tied = new List<(Face First, Face Second)>();
            for (int i = 0; i < pieces.Length; i++)
            {
                bool processFirst = IsBelowAverage(facts[i]);
                for (int j = i + 1; j < pieces.Length; j++)
                {
                    if (!processFirst && !IsBelowAverage(facts[j]))
                    {
                        continue;
                    }

                    if (!AreComparableChains(facts[i], facts[j]))
                    {
                        continue;
                    }

                    for (int a = 0; a < facts[i].Witnesses.Count; a++)
                    {
                        int b = DimensionAnalysis.FindDuplicateIndex(facts[i], a, facts[j]);
                        if (b < 0 || !IsEdge(facts[i], a) && !IsEdge(facts[j], b))
                        {
                            continue;
                        }

                        Face first = new(pieces[i].Chain, pieces[i].References[a]);
                        Face second = new(pieces[j].Chain, pieces[j].References[b]);
                        if (blocked.Contains(first) || blocked.Contains(second))
                        {
                            continue;
                        }

                        if (facts[i].Score is null || facts[j].Score is null)
                        {
                            issues.Add((pieces[i].Chain, pieces[j].Chain, FormatFace(first) + ": line score unavailable"));
                            blocked.Add(first);
                            blocked.Add(second);
                            continue;
                        }

                        int priority = Compare(facts[i], a, facts[j], b);
                        if (priority == 0)
                        {
                            tied.Add((first, second));
                        }
                        else
                        {
                            AddRemoval(candidates, priority > 0 ? second : first, priority > 0 ? first : second);
                        }
                    }
                }
            }

            foreach ((Face first, Face second) in tied)
            {
                Face? loser = ChooseByQuality(first, second);
                if (loser is Face chosen)
                {
                    AddRemoval(candidates, chosen, chosen == first ? second : first);
                }
            }

            // Проигравшая грань снимается один раз; грань, которая нужна победителю другого дубля, не снимается.
            var applied = new List<Removal>();
            var losers = new HashSet<Face>();
            var winners = new HashSet<Face>();
            foreach (Removal removal in candidates.OrderBy(candidate => CanonicalKey(candidate.Loser), StringComparer.Ordinal).ThenBy(candidate => CanonicalKey(candidate.Winner), StringComparer.Ordinal))
            {
                if (losers.Contains(removal.Loser) || winners.Contains(removal.Loser) || losers.Contains(removal.Winner)
                    || applied.Any(other => other.Loser.Chain == removal.Loser.Chain && other.FromStart == removal.FromStart))
                {
                    continue;
                }

                applied.Add(removal);
                losers.Add(removal.Loser);
                winners.Add(removal.Winner);
            }

            // Нельзя удалить цепочку до 1 грани, если эта единственная грань принята как победитель от другой цепочки.
            while (true)
            {
                int cancelIndex = FindProtectedSingleSurvivorRemoval(applied);
                if (cancelIndex < 0)
                {
                    break;
                }

                applied.RemoveAt(cancelIndex);
            }

            // Если после снятий у цепочки остаётся ≤ 1 грани, BuildPieces() удаляет всю линию целиком.
            return applied;
        }

        int FindProtectedSingleSurvivorRemoval(IReadOnlyList<Removal> appliedForRun)
        {
            for (int chain = 0; chain < chains.Count; chain++)
            {
                int remaining = end[chain] - start[chain] + 1 - appliedForRun.Count(other => other.Loser.Chain == chain);
                if (remaining != 1)
                {
                    continue;
                }

                bool hasAppliedStart = appliedForRun.Any(other => other.Loser.Chain == chain && other.FromStart);
                bool hasAppliedEnd = appliedForRun.Any(other => other.Loser.Chain == chain && !other.FromStart);
                int lo = start[chain] + (hasAppliedStart ? 1 : 0);
                int hi = end[chain] - (hasAppliedEnd ? 1 : 0);
                if (lo != hi)
                {
                    continue;
                }

                Face surviving = new(chain, order[chain][lo]);
                if (keptAsWinner.Contains(surviving) || appliedForRun.Any(other => other.Winner == surviving))
                {
                    for (int i = appliedForRun.Count - 1; i >= 0; i--)
                    {
                        if (appliedForRun[i].Loser.Chain == chain)
                        {
                            return i;
                        }
                    }
                }
            }

            return -1;
        }

        // Снять можно только крайнюю грань; не крайнюю оставляем как есть.
        void AddRemoval(List<Removal> candidates, Face loser, Face winner)
        {
            int[] chainOrder = order[loser.Chain];
            bool fromStart = chainOrder[start[loser.Chain]] == loser.Witness;
            if ((fromStart || chainOrder[end[loser.Chain]] == loser.Witness) && !IsUniqueConnector(loser, fromStart))
            {
                candidates.Add(new Removal(loser, fromStart, winner));
            }
        }

        // Правило уникального размера между стенами — см. LedgerConnectorMinMm: идём вглубь по граням Corner/Cross,
        // короткие сегменты пропускаем, первый сегмент длиннее минимума решает судьбу крайней грани.
        bool IsUniqueConnector(Face face, bool fromStart)
        {
            int piece = Array.FindIndex(pieces, candidate => candidate.Chain == face.Chain);
            int from = Array.IndexOf(pieces[piece].References, face.Witness);
            return IsUniqueConnectorSegment(facts, piece, from, fromStart, log);
        }

        // Лучший: >0 — первая грань, <0 — вторая, 0 — равенство.
        int Compare(ChainFact first, int a, ChainFact second, int b) => CompareWitnessPriority(first, a, second, b);

        // Спор: из двух вариантов (снять первую или вторую грань) берётся тот, у которого результат лучше по U/C/X/D/M; при равенстве — по каноническому ключу.
        Face? ChooseByQuality(Face first, Face second)
        {
            if (evaluateResult is not null)
            {
                PlanKey? removeFirst = Trial(first);
                PlanKey? removeSecond = Trial(second);
                if (removeFirst is not PlanKey a || removeSecond is not PlanKey b)
                {
                    issues.Add((first.Chain, second.Chain, FormatFace(first) + ": result quality unavailable"));
                    blocked.Add(first);
                    blocked.Add(second);
                    return null;
                }

                int byQuality = a.CompareTo(b);
                if (byQuality != 0)
                {
                    return byQuality > 0 ? first : second;
                }
            }

            return string.CompareOrdinal(CanonicalKey(first), CanonicalKey(second)) <= 0 ? second : first;
        }

        PlanKey? Trial(Face loser)
        {
            (int Start, int End) saved = (start[loser.Chain], end[loser.Chain]);
            int[] chainOrder = order[loser.Chain];
            if (end[loser.Chain] - start[loser.Chain] >= 1)
            {
                if (chainOrder[start[loser.Chain]] == loser.Witness)
                {
                    start[loser.Chain]++;
                }
                else if (chainOrder[end[loser.Chain]] == loser.Witness)
                {
                    end[loser.Chain]--;
                }
            }

            try
            {
                qualityEvaluations++;
                LedgerPiece[] trial = BuildPieces();
                LedgerPiece[] retained = isDiscarded is null ? trial : [.. trial.Where(piece => !isDiscarded(piece))];
                ChainFact[] retainedFacts = BuildFacts(retained);
                if (retainedFacts.Any(static fact => fact.Score is null))
                {
                    return null;
                }

                PlanVerification.Measurements audit = SegmentPlan.FilterExcusedMeasurements(
                    original,
                    PlanVerification.VerifyMeasurements(original, retainedFacts, unread: 0),
                    [.. removed.Select(static face => (face.Chain, face.Witness)), (loser.Chain, loser.Witness)]);
                return audit.MustRollback ? null : evaluateResult!(retained);
            }
            finally
            {
                (start[loser.Chain], end[loser.Chain]) = saved;
            }
        }

        void Apply(Removal removal)
        {
            if (removal.FromStart)
            {
                start[removal.Loser.Chain]++;
            }
            else
            {
                end[removal.Loser.Chain]--;
            }
        }

        LedgerPiece[] BuildPieces()
        {
            var pieces = new List<LedgerPiece>();
            for (int i = 0; i < chains.Count; i++)
            {
                if (end[i] - start[i] >= 1)
                {
                    pieces.Add(new LedgerPiece(i, [.. order[i].Skip(start[i]).Take(end[i] - start[i] + 1)]));
                }
            }

            LedgerPiece[] ordered = OrderPieces(chains, pieces);
            DimLine?[] sources = scorePieces(ordered);
            for (int i = 0; i < ordered.Length; i++)
            {
                ordered[i] = ordered[i] with { Source = sources[i] };
            }

            return ordered;
        }

        ChainFact[] BuildFacts(LedgerPiece[] pieces)
            => [.. pieces.Select(piece => chains[piece.Chain] with
            {
                Witnesses = [.. piece.References.Select(reference => chains[piece.Chain].Witnesses[reference])],
                Score = piece.Source?.Score,
            })];

        bool HasDuplicate(ChainFact[] facts, int piece, int witness)
            => facts.Where((other, j) => j != piece && AreComparableChains(facts[piece], other))
                .Any(other => DimensionAnalysis.FindDuplicateIndex(facts[piece], witness, other) >= 0);

        string FormatFace(Face face) => "#" + chains[face.Chain].TraceId + " " + FormatWitness(chains[face.Chain].Witnesses[face.Witness]);

        // Только после равного качества: геометрия грани, а не порядок цепочек в списке.
        string CanonicalKey(Face face) => CanonicalWitnessKey(chains[face.Chain], face.Witness, order[face.Chain]);
    }

    internal static bool IsUniquePriorityHost(WitnessFact loser, WitnessFact winner)
        => loser.ElementWeight < BoundaryWeight.Auxiliary
            && loser.HostId != 0
            && winner.HostId != loser.HostId;

    internal static bool IsUniqueConnectorSegment(IReadOnlyList<ChainFact> facts, int piece, int from, bool fromStart, Action<string>? log = null, int[]? orderedIndices = null)
    {
        ChainFact fact = facts[piece];
        int[] order = orderedIndices ?? [.. Enumerable.Range(0, fact.Witnesses.Count)];
        int pos = Array.IndexOf(order, from);
        if (pos < 0 || FacePriority(fact, from) > FaceRank.Cross)
        {
            return false;
        }

        int step = fromStart ? 1 : -1;
        int current = from;
        for (int nextPos = pos + step; nextPos >= 0 && nextPos < order.Length; nextPos += step)
        {
            int to = order[nextPos];
            if (FacePriority(fact, to) > FaceRank.Cross)
            {
                break;
            }

            double length = Math.Abs(fact.Witnesses[to].AlongMm - fact.Witnesses[current].AlongMm);
            if (length <= DimensionThresholds.LedgerConnectorMinMm)
            {
                current = to;
                continue;
            }

            bool inRange = length < DimensionThresholds.LedgerConnectorMaxMm;
            string? similar = inRange ? FindSimilarConnectorSegment(facts, piece, fact.Witnesses[current].AlongMm, fact.Witnesses[to].AlongMm, length) : null;
            log?.Invoke("connector #" + fact.TraceId + " " + FormatWitness(fact.Witnesses[from]) + " segment " + FormatWitness(fact.Witnesses[current]) + ".." + FormatWitness(fact.Witnesses[to]) + " " + FormatMillimeters(length)
                + ": " + (!inRange ? "too long" : similar ?? "unique, kept"));
            return inRange && similar is null;
        }

        return false;
    }

    private static string? FindSimilarConnectorSegment(IReadOnlyList<ChainFact> facts, int piece, double fromMm, double toMm, double length)
    {
        ChainFact fact = facts[piece];
        double low = Math.Min(fromMm, toMm);
        for (int j = 0; j < facts.Count; j++)
        {
            // UnifiedDuplicateMerge передаёт массив с null для линий без пары свидетелей.
            if (j == piece || facts[j] is null || !AreComparableChains(fact, facts[j]))
            {
                continue;
            }

            IReadOnlyList<WitnessFact> otherWitnesses = facts[j].Witnesses;
            for (int k = 1; k < otherWitnesses.Count; k++)
            {
                if (FacePriority(facts[j], k) > FaceRank.Cross || FacePriority(facts[j], k - 1) > FaceRank.Cross)
                {
                    continue;
                }

                double other = Math.Abs(otherWitnesses[k].AlongMm - otherWitnesses[k - 1].AlongMm);
                double otherLow = Math.Min(otherWitnesses[k].AlongMm, otherWitnesses[k - 1].AlongMm);
                if (Math.Abs(other - length) <= DimensionThresholds.LedgerUniqueSegmentToleranceMm
                    && Math.Abs(otherLow - low) <= DimensionThresholds.LedgerUniqueSegmentToleranceMm)
                {
                    return "similar #" + facts[j].TraceId + " " + FormatWitness(otherWitnesses[k - 1]) + ".." + FormatWitness(otherWitnesses[k]) + " " + FormatMillimeters(other);
                }
            }
        }

        return null;
    }

    // Лучший: >0 — первая грань, <0 — вторая, 0 — равенство.
    internal static int CompareWitnessPriority(ChainFact first, int a, ChainFact second, int b)
    {
        int weight = CompareWeight(first.Witnesses[a], second.Witnesses[b]);
        if (weight != 0)
        {
            return weight;
        }

        int byPriority = FacePriority(second, b).CompareTo(FacePriority(first, a));
        if (byPriority != 0)
        {
            return byPriority;
        }

        double left = first.Score!.Value.Total;
        double right = second.Score!.Value.Total;
        if (Math.Abs(left - right) >= DimensionThresholds.DimLineScoreTieShare)
        {
            return left > right ? 1 : -1;
        }

        return first.ShiftScore.CompareTo(second.ShiftScore);
    }

    internal static string CanonicalWitnessKey(ChainFact fact, int witnessIndex, IReadOnlyList<int> chainOrder)
    {
        static string Number(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
        WitnessFact witness = fact.Witnesses[witnessIndex];
        return string.Join(":", Number(fact.Dx), Number(fact.Dy), Number(fact.PerpMm), Number(witness.AlongMm), witness.ReferenceKey, witness.HostId.ToString(CultureInfo.InvariantCulture),
            string.Join(";", chainOrder.Select(index => Number(fact.Witnesses[index].AlongMm))));
    }

    private static bool IsEdge(ChainFact fact, int witness) => witness == 0 || witness == fact.Witnesses.Count - 1;

    internal static LedgerPiece[] OrderPieces(IReadOnlyList<ChainFact> chains, IReadOnlyList<LedgerPiece> pieces) =>
        [.. pieces.OrderBy(piece => chains[piece.Chain].IsPerimeter ? 0 : 1).ThenBy(piece => PieceKey(chains[piece.Chain], piece.References), StringComparer.Ordinal)];

    private static string PieceKey(ChainFact fact, IReadOnlyList<int> references)
    {
        static string Number(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
        static string Text(string value) => value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
        string Witness(int index)
        {
            WitnessFact witness = fact.Witnesses[index];
            return string.Join(":", Number(witness.AlongMm), Number(witness.PerpMinMm), Number(witness.PerpMaxMm),
                Text(witness.ReferenceKey), witness.HostId.ToString(CultureInfo.InvariantCulture), (int)witness.Host, witness.CrossesLine, witness.IsCorner);
        }
        // Creation order alone: never a score/length/TraceId priority. Original chain/reference indices stay intact.
        return string.Join(":", Number(fact.Dx), Number(fact.Dy), Number(fact.PerpMm), Number(fact.ShiftNormal.X), Number(fact.ShiftNormal.Y),
            Text(fact.Room), fact.RoomCount, fact.FrontGapMm, string.Join(";", references.Select(Witness)));
    }

    // Вес грани по приоритету: меньше — важнее.
    internal enum FaceRank
    {
        Corner = 1, // угол помещения
        Cross, // грань поперечной стены
        Line, // через грань проходит линия
        Inner, // внутренняя
        End, // конечная (начало/конец цепочки)
    }

    internal static FaceRank FacePriority(ChainFact chain, int index)
    {
        WitnessFact witness = chain.Witnesses[index];
        if (witness.IsCorner)
        {
            return FaceRank.Corner;
        }

        bool measuredWall = witness.Host == WitnessHost.Crossing && chain.Witnesses.Any(other => other.Host == WitnessHost.Crossing
            && other.HostId == witness.HostId && Math.Abs(other.AlongMm - witness.AlongMm) > DimensionThresholds.CornerJoinMm);
        if (measuredWall)
        {
            return FaceRank.Cross;
        }

        if (witness.CrossesLine)
        {
            return FaceRank.Line;
        }

        return DimensionAnalysis.IsEnd(chain, witness) ? FaceRank.End : FaceRank.Inner;
    }

    internal static string FormatWitness(WitnessFact witness) => witness.HostId + "@" + FormatMillimeters(witness.AlongMm);

    private static string FormatMillimeters(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    // Грань с меньшим номером веса важнее (Grid = Auxiliary); остальные свойства грани входят в FacePriority.
    private static int CompareWeight(WitnessFact witness, WitnessFact other) => other.ElementWeight.CompareTo(witness.ElementWeight);

    internal static (double MinMm, double MaxMm)? FindRetainedExtent(ChainFact chain, bool[] keep, double minMm, double maxMm)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        for (int k = 0; k < keep.Length; k++)
        {
            if (keep[k])
            {
                min = Math.Min(min, chain.Witnesses[k].AlongMm);
                max = Math.Max(max, chain.Witnesses[k].AlongMm);
            }
        }

        if (double.IsPositiveInfinity(min))
        {
            return null;
        }

        double start = min - chain.AlongMinMm > DimensionThresholds.CornerJoinMm ? min - TrimTailMm : minMm;
        double end = chain.AlongMaxMm - max > DimensionThresholds.CornerJoinMm ? max + TrimTailMm : maxMm;
        return (start, end);
    }

    internal static List<LabelFact> BuildSegmentLabels(IReadOnlyList<WitnessFact> witnesses, Func<int, double> widthMm, double heightMm)
    {
        double[] along = [.. witnesses.Select(static witness => witness.AlongMm).OrderBy(static value => value)];
        var labels = new List<LabelFact>(Math.Max(0, along.Length - 1));
        for (int k = 1; k < along.Length; k++)
        {
            long value = (long)Math.Round(along[k] - along[k - 1]);
            if (value > 0)
            {
                labels.Add(new LabelFact(widthMm(value.ToString(CultureInfo.InvariantCulture).Length), heightMm, false));
            }
        }

        return labels;
    }
}
