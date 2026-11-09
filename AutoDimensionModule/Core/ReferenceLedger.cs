using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

internal readonly record struct LedgerOwner(int Chain, int Witness);

internal static class ReferenceLedger
{
    internal sealed record LedgerPiece(int Chain, int[] References)
    {
        internal DimLine? Source { get; init; }
    }

    internal sealed record SegmentPlan(LedgerPiece[] Pieces, (int Chain, int Other, string Reason)[] Issues, int RemovedSegments)
    {
        internal int QualityEvaluations { get; init; }
    }

    private sealed record SegmentStar(int Piece, (int Chain, int Edge) Owner, (int Chain, int Edge)[] Members, double Score, double Normal, bool Preferred, bool Disputed, bool Conflicting, string Key);

    private sealed record SegmentBatch(SegmentStar[] Stars, (int Chain, int Edge)[] Removed, string Key);

    private readonly record struct SegmentCandidate(int Chain, int Start, int End);

    private const double TrimTailMm = 100;
    private const double MinimumComparableOverlapMm = 30;

    internal static bool IsShortenedBelowMinimum(double originalLength, double retainedLength)
        => retainedLength < originalLength && UnitManager.FootToMm(retainedLength, 9) < DimensionThresholds.RetainedLineMinLengthMm;

    private static bool AreComparableChains(ChainFact first, ChainFact second)
    {
        if (!DimensionAnalysis.AreNeighboringChains(first, second)
            || Math.Min(first.AlongMaxMm, second.AlongMaxMm) - Math.Max(first.AlongMinMm, second.AlongMinMm) <= MinimumComparableOverlapMm)
        {
            return false;
        }

        bool hasRelationData = first.ReferenceElementIds.Count > 0 || second.ReferenceElementIds.Count > 0
            || first.RoomIds.Count > 0 || second.RoomIds.Count > 0;
        return !hasRelationData
            || new HashSet<long>(first.ReferenceElementIds).Overlaps(second.ReferenceElementIds)
            || new HashSet<long>(first.RoomIds).Overlaps(second.RoomIds);
    }

    private static bool HasComparableOverlap(DimLine first, DimLine second)
    {
        (double alongMin, double alongMax, _) = second.ProjectInto(first);
        return Math.Min(first.AlongMax, alongMax) - Math.Max(first.AlongMin, alongMin) > UnitManager.MmToFoot(MinimumComparableOverlapMm);
    }

    internal static IReadOnlyList<long> CollectRoomIds(DimLine line)
        => [.. line.Rooms.Concat(line.EnteredRooms).Select(static room => ElementIdHelper.GetRaw(room.Id)).Distinct()];

    internal static LedgerOwner?[][] AssignWitnessOwners(IReadOnlyList<ChainFact> chains)
    {
        int count = chains.Count;
        var neighbors = new List<int>[count];
        var owners = new LedgerOwner?[count][];
        // shortcut: line scores are the pre-ledger snapshot; refresh after each deletion in the measured segmentation step.
        double[] scores = [.. chains.Select(static chain => chain.Score?.Total ?? 0)];
        for (int i = 0; i < count; i++)
        {
            neighbors[i] = [];
            owners[i] = new LedgerOwner?[chains[i].Witnesses.Count];
            for (int j = 0; j < count; j++)
            {
                if (j != i && AreComparableChains(chains[i], chains[j]))
                {
                    neighbors[i].Add(j);
                }
            }
        }

        for (int i = 0; i < count; i++)
        {
            bool wholeChain = neighbors[i].Any(j => IsFullyCovered(chains[i], chains[j]));
            for (int k = 0; k < owners[i].Length; k++)
            {
                owners[i][k] = ChooseOwner(i, k, wholeChain);
            }
        }

        RemoveCycles(owners);
        return owners;

        LedgerOwner? ChooseOwner(int i, int k, bool wholeChain)
        {
            ChainFact chain = chains[i];
            WitnessFact witness = chain.Witnesses[k];
            var candidates = new List<LedgerOwner> { new(i, k) };
            foreach (int j in neighbors[i])
            {
                int index = DimensionAnalysis.FindDuplicateIndex(chain, k, chains[j]);
                if (index < 0)
                {
                    continue;
                }

                if (DimensionAnalysis.IsEnd(chain, witness) && !CoversNextWitness(chains[j], chain, witness))
                {
                    continue;
                }

                candidates.Add(new LedgerOwner(j, index));
            }

            bool wall = candidates.Any(owner => chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid);
            bool perimeter = candidates.Any(owner => (!wall || chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid) && chains[owner.Chain].IsPerimeter);
            if (candidates.Any(owner => HasPriority(owner) && chains[owner.Chain].Score is null))
            {
                return null;
            }

            double best = double.NegativeInfinity;
            foreach (LedgerOwner candidate in candidates)
            {
                if (HasPriority(candidate))
                {
                    best = Math.Max(best, Value(candidate));
                }
            }

            LedgerOwner? selected = null;
            double bestNormal = double.NegativeInfinity;
            foreach (LedgerOwner candidate in candidates)
            {
                if (!HasPriority(candidate) || (Value(candidate) < best && best - Value(candidate) >= DimensionThresholds.DimLineScoreTieShare))
                {
                    continue;
                }

                double normal = chains[candidate.Chain].ShiftNormal.Y - chains[candidate.Chain].ShiftNormal.X;
                if (normal > bestNormal + GeometryUtils.SegmentMergePredicate.AlmostEqualTolerance)
                {
                    selected = candidate;
                    bestNormal = normal;
                }
                else if (Math.Abs(normal - bestNormal) < GeometryUtils.SegmentMergePredicate.AlmostEqualTolerance && candidate.Chain == i)
                {
                    selected = candidate;
                }
            }

            return selected is { } found && found.Chain != i ? found : null;

            bool HasPriority(LedgerOwner owner) => (!wall || chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid)
                && (!perimeter || chains[owner.Chain].IsPerimeter);

            double Value(LedgerOwner owner) => scores[owner.Chain] + (wholeChain ? 0 : FaceScore(chains[owner.Chain], owner.Witness));
        }
    }

    internal static SegmentPlan BuildSegments(IReadOnlyList<ChainFact> chains, Func<IReadOnlyList<LedgerPiece>, DimLine?[]> scorePieces, Func<IReadOnlyList<LedgerPiece>, PlanKey?>? evaluateResult = null, Action<string>? log = null, Func<LedgerPiece, bool>? isDiscarded = null)
    {
        int[][] order = [.. chains.Select(chain => Enumerable.Range(0, chain.Witnesses.Count).OrderBy(i => chain.Witnesses[i].AlongMm).ToArray())];
        bool[][] active = [.. order.Select(indices => Enumerable.Repeat(true, Math.Max(0, indices.Length - 1)).ToArray())];
        var locked = new HashSet<(int Chain, int Edge)>();
        int removed = 0;
        int qualityEvaluations = 0;
        while (true)
        {
            LedgerPiece[] pieces = BuildPieces();
            ChainFact[] facts = BuildFacts(pieces);
            (_, string[][] reasons) = FindSegmentOwners(facts);
            var stars = new List<SegmentStar>();
            for (int i = 0; i < pieces.Length; i++)
            {
                for (int edge = 0; edge + 1 < pieces[i].References.Length; edge++)
                {
                    var owner = OriginalEdge(i, edge);
                    if (locked.Contains(owner))
                    {
                        continue;
                    }
                    var candidates = new List<SegmentCandidate> { new(i, edge, edge + 1) };
                    var members = new List<(int Chain, int Edge)> { owner };
                    for (int j = 0; j < pieces.Length; j++)
                    {
                        if (i == j || pieces[i].Chain == pieces[j].Chain || !AreComparableChains(facts[i], facts[j]))
                        {
                            continue;
                        }
                        int first = DimensionAnalysis.FindDuplicateIndex(facts[i], edge, facts[j]);
                        int last = DimensionAnalysis.FindDuplicateIndex(facts[i], edge + 1, facts[j]);
                        if (first >= 0 && last >= 0 && Math.Abs(first - last) == 1
                            && IsMatchingSegment(facts[j], Math.Min(first, last), Math.Max(first, last), facts[i]))
                        {
                            candidates.Add(new SegmentCandidate(j, first, last));
                            members.Add(OriginalEdge(j, Math.Min(first, last)));
                        }
                    }
                    if (members.Count < 2 || members.Any(locked.Contains) || candidates.Any(candidate => facts[candidate.Chain].Score is null))
                    {
                        continue;
                    }
                    (LedgerOwner[] preferred, string reason) = ChooseSegmentOwner(facts, candidates);
                    stars.Add(new SegmentStar(i, owner, [.. members], facts[i].Score!.Value.Total,
                        facts[i].ShiftNormal.Y - facts[i].ShiftNormal.X, preferred.Length == 0,
                        reason.Length > 0, reason is "segment endpoint Grid/perimeter priorities conflict" or "segment endpoint face priorities conflict", CanonicalKey(owner.Chain, owner.Edge)));
                }
            }

            if (stars.Count == 0)
            {
                return Finish();
            }
            SegmentStar[] eligible = [.. stars.Where(static star => star.Preferred)];
            if (eligible.Length == 0)
            {
                eligible = [.. stars];
            }
            double score = eligible.Max(static star => star.Score);
            SegmentStar[] band = [.. eligible.Where(star => star.Score == score || score - star.Score < DimensionThresholds.DimLineScoreTieShare)];
            double normal = band.Max(static star => star.Normal);
            var contenders = new HashSet<SegmentStar>(band.Where(star => Math.Abs(star.Normal - normal) < GeometryUtils.SegmentMergePredicate.AlmostEqualTolerance));
            // A disputed measurement admits every competing complete owner, even outside the raw scheduling-score band.
            bool expanded;
            do
            {
                expanded = false;
                HashSet<(int Chain, int Edge)> touched = [.. contenders.SelectMany(static star => star.Members)];
                foreach (SegmentStar dispute in stars.Where(star => star.Disputed && star.Members.Any(touched.Contains)))
                {
                    foreach (SegmentStar contender in stars.Where(star => dispute.Members.Contains(star.Owner) && (dispute.Conflicting || star.Preferred)))
                    {
                        expanded |= contenders.Add(contender);
                    }
                }
            } while (expanded);

            SegmentStar seed = contenders.OrderBy(static s => s.Key, StringComparer.Ordinal).First();
            var component = new HashSet<SegmentStar> { seed };
            var queue = new Queue<SegmentStar>();
            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                SegmentStar current = queue.Dequeue();
                foreach (SegmentStar other in contenders)
                {
                    if (component.Contains(other))
                    {
                        continue;
                    }

                    if (other.Piece == current.Piece || other.Members.Any(current.Members.Contains))
                    {
                        component.Add(other);
                        queue.Enqueue(other);
                    }
                }
            }
            contenders = component;

            // One current owner piece elects all of its compatible eligible original edges atomically.
            SegmentBatch[] batches = [.. contenders.GroupBy(static star => star.Piece).SelectMany(group =>
            {
                SegmentStar[] owners = [.. group];
                HashSet<(int Chain, int Edge)> roots = [.. owners.Select(static star => star.Owner)];
                bool compatible = owners.All(star => star.Members.All(member => member == star.Owner || !roots.Contains(member) && !locked.Contains(member)));
                for (int i = 0; i < owners.Length && compatible; i++)
                {
                    for (int j = i + 1; j < owners.Length && compatible; j++)
                    {
                        ChainFact left = RootFact(owners[i]), right = RootFact(owners[j]);
                        compatible = !IsMatchingSegment(left, 0, 1, right) || !IsMatchingSegment(right, 0, 1, left);
                    }
                }
                // Incompatible roots remain separate complete alternatives; never silently omit a required deletion.
                return compatible ? [Batch(owners)] : owners.Select(star => Batch([star]));

                SegmentBatch Batch(SegmentStar[] elected) => new(elected,
                    [.. elected.SelectMany(star => star.Members.Where(member => member != star.Owner)).Distinct()],
                    string.Join(";", elected.Select(static star => star.Key).OrderBy(static key => key, StringComparer.Ordinal)));
                ChainFact RootFact(SegmentStar star) => chains[star.Owner.Chain] with
                {
                    Witnesses = [chains[star.Owner.Chain].Witnesses[order[star.Owner.Chain][star.Owner.Edge]],
                        chains[star.Owner.Chain].Witnesses[order[star.Owner.Chain][star.Owner.Edge + 1]]],
                };
            })];
            bool compareQuality = contenders.Any(static star => star.Disputed);
            SegmentBatch? best = null;
            PlanKey? bestQuality = null;
            bool unknown = false;
            SegmentBatch[] individual = [.. batches.Where(static batch => batch.Stars.Length > 1)
                .SelectMany(static batch => batch.Stars.Select(star => new SegmentBatch([star],
                    [.. star.Members.Where(member => member != star.Owner)], star.Key)))];
            for (int phase = 0; phase < 2 && best is null && !unknown; phase++)
            {
                foreach (SegmentBatch contender in phase == 0 ? batches : individual)
                {
                    foreach (var member in contender.Removed)
                    {
                        active[member.Chain][member.Edge] = false;
                    }
                    try
                    {
                        LedgerPiece[] trial = BuildPieces();
                        if (SplitsChain(trial) || DropsInteriorCrossingFace(pieces, contender, trial))
                        {
                            continue;
                        }
                        LedgerPiece[] retained = isDiscarded is null ? trial : [.. trial.Where(piece => !isDiscarded(piece))];
                        ChainFact[] trialFacts = BuildFacts(retained);
                        if (!PreservesMeasurements(retained, trialFacts))
                        {
                            continue;
                        }
                        if (trialFacts.Any(static fact => fact.Score is null))
                        {
                            unknown = true;
                            continue;
                        }
                        PlanKey? quality = new PlanKey(0, 0, 0, 0);
                        if (compareQuality)
                        {
                            qualityEvaluations++;
                            quality = evaluateResult?.Invoke(retained);
                        }
                        if (quality is not PlanKey known)
                        {
                            unknown = true;
                            continue;
                        }
                        if (best is null || known.CompareTo(bestQuality!.Value) > 0
                            || known.CompareTo(bestQuality!.Value) == 0 && string.CompareOrdinal(contender.Key, best.Key) < 0)
                        {
                            best = contender;
                            bestQuality = known;
                        }
                    }
                    finally
                    {
                        foreach (var member in contender.Removed)
                        {
                            active[member.Chain][member.Edge] = true;
                        }
                    }
                }
            }
            if (unknown)
            {
                foreach (string[] chainReasons in reasons)
                {
                    for (int edge = 0; edge < chainReasons.Length; edge++)
                    {
                        chainReasons[edge] = "result quality unavailable";
                    }
                }
                return Finish();
            }
            if (best is null)
            {
                foreach (var member in contenders.SelectMany(static star => star.Members))
                {
                    locked.Add(member);
                }
                continue;
            }
            foreach (SegmentStar owner in best.Stars)
            {
                locked.Add(owner.Owner);
                string Edge((int Chain, int Edge) edge) => "#" + chains[edge.Chain].TraceId + " "
                    + FormatWitness(chains[edge.Chain].Witnesses[order[edge.Chain][edge.Edge]]) + ".."
                    + FormatWitness(chains[edge.Chain].Witnesses[order[edge.Chain][edge.Edge + 1]]);
                log?.Invoke(
                    "segment owner " + Edge(owner.Owner) + " removes " + string.Join("; ", owner.Members.Where(member => member != owner.Owner).Select(Edge)));
            }
            foreach (var member in best.Removed)
            {
                active[member.Chain][member.Edge] = false;
                removed++;
            }

            (int Chain, int Edge) OriginalEdge(int piece, int edge) =>
                (pieces[piece].Chain, Array.IndexOf(order[pieces[piece].Chain], pieces[piece].References[edge]));

            SegmentPlan Finish() => new(pieces, DescribeRemaining(pieces, facts, reasons), removed) { QualityEvaluations = qualityEvaluations };
        }

        string CanonicalKey(int chain, int edge)
        {
            ChainFact fact = chains[chain];
            // Used only after equal complete-result quality; geometry/reference identity never replaces a score or quality comparison.
            string Support(int index)
            {
                WitnessFact witness = fact.Witnesses[index];
                return witness.AlongMm.ToString("G17", CultureInfo.InvariantCulture) + ":" + witness.ReferenceKey + ":" + witness.HostId.ToString(CultureInfo.InvariantCulture);
            }
            return string.Join(":", fact.Dx.ToString("G17", CultureInfo.InvariantCulture), fact.Dy.ToString("G17", CultureInfo.InvariantCulture),
                fact.PerpMm.ToString("G17", CultureInfo.InvariantCulture), Support(order[chain][edge]), Support(order[chain][edge + 1]),
                string.Join(";", order[chain].Select(Support)));
        }

        static bool SplitsChain(LedgerPiece[] trial) => trial.GroupBy(static piece => piece.Chain).Any(static group => group.Count() > 1);

        // Удаление не должно убирать внутреннюю грань пересекающей стены; крайнюю грань куска убрать можно.
        bool DropsInteriorCrossingFace(LedgerPiece[] current, SegmentBatch contender, LedgerPiece[] trial)
            => contender.Removed.Select(static member => member.Chain).Distinct()
                .SelectMany(i => chains[i].Witnesses.Select((witness, k) => (witness, i, k)))
                .Any(item => item.witness.Host == WitnessHost.Crossing
                    && chains[item.i].Witnesses.Any(other => other.HostId == item.witness.HostId && other.CrossesLine)
                    && current.Any(piece => piece.Chain == item.i && piece.References.Contains(item.k))
                    && !trial.Any(piece => piece.Chain == item.i && piece.References.Contains(item.k))
                    && (!trial.Any(piece => piece.Chain == item.i)
                        || !current.Any(piece => piece.Chain == item.i
                            && (piece.References[0] == item.k || piece.References[piece.References.Length - 1] == item.k))));

        LedgerPiece[] BuildPieces()
        {
            var pieces = new List<LedgerPiece>();
            for (int i = 0; i < active.Length; i++)
            {
                for (int edge = 0; edge < active[i].Length;)
                {
                    if (!active[i][edge])
                    {
                        edge++;
                        continue;
                    }

                    int start = edge++;
                    while (edge < active[i].Length && active[i][edge])
                    {
                        edge++;
                    }

                    pieces.Add(new LedgerPiece(i, [.. order[i].Skip(start).Take(edge - start + 1)]));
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

        bool PreservesMeasurements(LedgerPiece[] pieces, ChainFact[] facts)
        {
            for (int chain = 0; chain < order.Length; chain++)
            {
                for (int edge = 0; edge < active[chain].Length; edge++)
                {
                    if (active[chain][edge])
                    {
                        continue;
                    }

                    bool covered = false;
                    for (int i = 0; i < pieces.Length && !covered; i++)
                    {
                        covered = AreComparableChains(chains[chain], facts[i])
                            && IsMatchingSegment(chains[chain], order[chain][edge], order[chain][edge + 1], facts[i]);
                    }

                    if (!covered)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        (int Chain, int Other, string Reason)[] DescribeRemaining(LedgerPiece[] pieces, ChainFact[] facts, string[][] reasons)
        {
            var issues = new List<(int, int, string)>();
            for (int i = 0; i < pieces.Length; i++)
            {
                for (int j = i + 1; j < pieces.Length; j++)
                {
                    if (pieces[i].Chain == pieces[j].Chain || !AreComparableChains(facts[i], facts[j]))
                    {
                        continue;
                    }

                    for (int edge = 0; edge + 1 < facts[i].Witnesses.Count; edge++)
                    {
                        if (IsMatchingSegment(facts[i], edge, edge + 1, facts[j]))
                        {
                            int first = DimensionAnalysis.FindDuplicateIndex(facts[i], edge, facts[j]);
                            int last = DimensionAnalysis.FindDuplicateIndex(facts[i], edge + 1, facts[j]);
                            int otherEdge = Math.Min(first, last);
                            string reason = reasons[i][edge].Length > 0 ? reasons[i][edge]
                                : reasons[j][otherEdge].Length > 0 ? reasons[j][otherEdge] : "no safe retained owner";
                            string segment = FormatWitness(facts[i].Witnesses[edge]) + ".." + FormatWitness(facts[i].Witnesses[edge + 1]);
                            issues.Add((pieces[i].Chain, pieces[j].Chain, segment + ": " + reason));
                        }
                    }
                }
            }

            return [.. issues];
        }
    }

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

    private static bool IsMatchingSegment(ChainFact source, int start, int end, ChainFact target)
    {
        int first = DimensionAnalysis.FindDuplicateIndex(source, start, target);
        int last = DimensionAnalysis.FindDuplicateIndex(source, end, target);
        return first >= 0 && last >= 0 && Math.Abs(first - last) == 1;
    }

    private static (LedgerOwner[][][] Owners, string[][] Reasons) FindSegmentOwners(IReadOnlyList<ChainFact> chains)
    {
        var owners = new LedgerOwner[chains.Count][][];
        var reasons = new string[chains.Count][];
        for (int i = 0; i < chains.Count; i++)
        {
            int count = Math.Max(0, chains[i].Witnesses.Count - 1);
            owners[i] = new LedgerOwner[count][];
            reasons[i] = new string[count];
            for (int edge = 0; edge < count; edge++)
            {
                var candidates = new List<SegmentCandidate> { new(i, edge, edge + 1) };
                for (int j = 0; j < chains.Count; j++)
                {
                    if (i == j || !AreComparableChains(chains[i], chains[j]))
                    {
                        continue;
                    }

                    int start = DimensionAnalysis.FindDuplicateIndex(chains[i], edge, chains[j]);
                    int end = DimensionAnalysis.FindDuplicateIndex(chains[i], edge + 1, chains[j]);
                    if (start >= 0 && end >= 0 && Math.Abs(start - end) == 1)
                    {
                        candidates.Add(new SegmentCandidate(j, start, end));
                    }
                }

                (owners[i][edge], reasons[i][edge]) = ChooseSegmentOwner(chains, candidates);
            }
        }

        return (owners, reasons);
    }

    private static (LedgerOwner[] Owners, string Reason) ChooseSegmentOwner(IReadOnlyList<ChainFact> chains, List<SegmentCandidate> candidates)
    {
        if (candidates.Count < 2)
        {
            return ([], string.Empty);
        }

        HashSet<int> hard = Eligible(start: true);
        hard.IntersectWith(Eligible(start: false));
        if (hard.Count == 0)
        {
            return ([], "segment endpoint Grid/perimeter priorities conflict");
        }

        if (hard.Any(index => chains[candidates[index].Chain].Score is null))
        {
            return ([], "line score unavailable");
        }

        bool wholeChain = candidates.Skip(1).Any(candidate => IsFullyCovered(chains[candidates[0].Chain], chains[candidate.Chain]));
        HashSet<int> common = Leaders(start: true, removeInterior: false, lineOnly: wholeChain);
        common.IntersectWith(Leaders(start: false, removeInterior: false, lineOnly: wholeChain));
        if (common.Count == 0)
        {
            common = Leaders(start: true, removeInterior: true, lineOnly: false);
            common.IntersectWith(Leaders(start: false, removeInterior: true, lineOnly: false));
            if (common.Count == 0)
            {
                return ([], "segment endpoint face priorities conflict");
            }

            // Cutting the duplicate keeps endpoints for distinct neighbors; the covered two-support measurement uses the existing line rule.
            common = Leaders(start: true, removeInterior: true, lineOnly: true);
        }

        if (common.Contains(0))
        {
            return ([], common.Count > 1 ? "line/face score and shift direction tie" : string.Empty);
        }

        return ([.. common.Select(index => new LedgerOwner(candidates[index].Chain, Math.Min(candidates[index].Start, candidates[index].End)))], string.Empty);

        HashSet<int> Eligible(bool start)
        {
            bool wall = candidates.Any(candidate => Witness(candidate, start).Host != WitnessHost.Grid);
            bool perimeter = candidates.Any(candidate => (!wall || Witness(candidate, start).Host != WitnessHost.Grid) && chains[candidate.Chain].IsPerimeter);
            return [.. Enumerable.Range(0, candidates.Count).Where(index => (!wall || Witness(candidates[index], start).Host != WitnessHost.Grid)
                && (!perimeter || chains[candidates[index].Chain].IsPerimeter))];
        }

        HashSet<int> Leaders(bool start, bool removeInterior, bool lineOnly)
        {
            double best = hard.Max(index => Value(candidates[index], start, removeInterior, lineOnly));
            int[] tied = [.. hard.Where(index => Value(candidates[index], start, removeInterior, lineOnly) == best
                || best - Value(candidates[index], start, removeInterior, lineOnly) < DimensionThresholds.DimLineScoreTieShare)];
            double normal = tied.Max(index => chains[candidates[index].Chain].ShiftNormal.Y - chains[candidates[index].Chain].ShiftNormal.X);
            return [.. tied.Where(index => Math.Abs(chains[candidates[index].Chain].ShiftNormal.Y - chains[candidates[index].Chain].ShiftNormal.X - normal)
                < GeometryUtils.SegmentMergePredicate.AlmostEqualTolerance)];
        }

        double Value(SegmentCandidate candidate, bool start, bool removeInterior, bool lineOnly)
        {
            ChainFact chain = chains[candidate.Chain];
            int witness = start ? candidate.Start : candidate.End;
            double face = lineOnly ? 0 : FaceScore(chain, witness);
            if (removeInterior && !lineOnly && !DimensionAnalysis.IsEnd(chain, chain.Witnesses[witness]))
            {
                face -= 0.5;
            }

            return chain.Score!.Value.Total + face;
        }

        WitnessFact Witness(SegmentCandidate candidate, bool start) => chains[candidate.Chain].Witnesses[start ? candidate.Start : candidate.End];
    }

    private static bool IsFullyCovered(ChainFact chain, ChainFact other)
        => chain.Witnesses.Count >= 2 && Enumerable.Range(0, chain.Witnesses.Count).All(k => IsWitnessCovered(chain, k, other));

    private static double FaceScore(ChainFact chain, int index)
    {
        WitnessFact witness = chain.Witnesses[index];
        bool measuredWall = witness.Host == WitnessHost.Crossing && chain.Witnesses.Any(other => other.Host == WitnessHost.Crossing
            && other.HostId == witness.HostId && Math.Abs(other.AlongMm - witness.AlongMm) > DimensionThresholds.CornerJoinMm);
        return (witness.IsCorner ? 0.5 : 0) + (witness.CrossesLine ? 0.5 : 0)
            + (DimensionAnalysis.IsEnd(chain, witness) ? 0 : 0.5) + (measuredWall ? 0.5 : 0);
    }

    internal static string FormatWitness(WitnessFact witness) => witness.HostId + "@" + FormatMillimeters(witness.AlongMm);

    private static string FormatMillimeters(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    private static bool IsWitnessCovered(ChainFact chain, int witness, ChainFact other)
    {
        int index = DimensionAnalysis.FindDuplicateIndex(chain, witness, other);
        return index >= 0 && CompareKind(chain.Witnesses[witness], other.Witnesses[index]) <= 0;
    }

    // Grid уступает любой другой грани; остальные свойства грани входят в FaceScore.
    private static int CompareKind(WitnessFact witness, WitnessFact other)
    {
        bool grid = witness.Host == WitnessHost.Grid;
        if (grid != (other.Host == WitnessHost.Grid))
        {
            return grid ? -1 : 1;
        }

        return 0;
    }

    // Крайняя грань уступает, только если сосед доходит до соседней с ней грани цепочки: иначе её отрезок останется неизмеренным.
    // shortcut: проверяется протяжённость соседа, а не его грани на обоих концах отрезка; уточнить, если на чертеже пропадут отрезки у краёв.
    private static bool CoversNextWitness(ChainFact neighbor, ChainFact chain, WitnessFact witness)
    {
        bool atStart = witness.AlongMm - chain.AlongMinMm <= chain.AlongMaxMm - witness.AlongMm;
        double[] next = [.. chain.Witnesses.Select(static found => found.AlongMm).Where(along => atStart ? along > witness.AlongMm : along < witness.AlongMm)];
        if (next.Length == 0)
        {
            return true;
        }

        double nearest = atStart ? next.Min() : next.Max();
        return neighbor.AlongMinMm - FaceDuplicates.AlongMm < nearest && nearest < neighbor.AlongMaxMm + FaceDuplicates.AlongMm;
    }

    private static void RemoveCycles(LedgerOwner?[][] owners)
    {
        var path = new List<LedgerOwner>();
        for (int i = 0; i < owners.Length; i++)
        {
            for (int k = 0; k < owners[i].Length; k++)
            {
                path.Clear();
                var node = new LedgerOwner(i, k);
                while (owners[node.Chain][node.Witness] is LedgerOwner next)
                {
                    int cycle = path.IndexOf(node);
                    if (cycle >= 0)
                    {
                        for (int p = cycle; p < path.Count; p++)
                        {
                            LedgerOwner member = path[p];
                            owners[member.Chain][member.Witness] = null;
                        }

                        break;
                    }

                    path.Add(node);
                    node = next;
                }
            }
        }
    }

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

    internal static (int[] Counts, int[][] Partners) CountSharedDuplicates(
        IReadOnlyList<long[]> ids, IReadOnlyList<string[]> faces, IReadOnlyList<DimLine> lines, IReadOnlyList<double[]>? fromStartMm = null)
    {
        HashSet<long>[] sets = [.. ids.Select(static row => new HashSet<long>(row))];
        HashSet<long>[] rooms = [.. lines.Select(static line => new HashSet<long>(line.Rooms.Concat(line.EnteredRooms).Select(static room => ElementIdHelper.GetRaw(room.Id))))];
        var hits = new List<(int Face, int Partner)>[faces.Count];
        for (int i = 0; i < hits.Length; i++)
        {
            hits[i] = [];
        }

        for (int i = 0; i < faces.Count; i++)
        {
            if (faces[i].Length == 0)
            {
                continue;
            }

            double[] first = fromStartMm is null ? [] : fromStartMm[i];
            for (int other = i + 1; other < faces.Count; other++)
            {
                if (faces[other].Length == 0 || !SharesUsableReferences(i, other))
                {
                    continue;
                }

                foreach ((int k, int m) in FaceDuplicates.MatchFaces(faces[i], first, faces[other], OnAxisOf(i, other)))
                {
                    hits[i].Add((k, other));
                    hits[other].Add((m, i));
                }
            }
        }

        return (
            [.. hits.Select(static line => line.Select(static hit => hit.Face).Distinct().Count())],
            [.. hits.Select(static line => line.OrderBy(static hit => hit.Face).ThenBy(static hit => hit.Partner).Select(static hit => hit.Partner).Distinct().ToArray())]);

        // Positions of a line's faces along the direction of another line.
        double[] OnAxisOf(int axisLine, int line)
            => fromStartMm is null ? [] : lines[line].ProjectFacePositionsMm(fromStartMm[line], lines[axisLine].Direction);

        // Each pair is asked once, so nothing is cached.
        bool SharesUsableReferences(int i, int other)
        {
            // Two hole-edge lines of one opening need not name the same host or room: neighbouring and overlapping is enough.
            bool bothRoomHoles = lines[i].Weight == BoundaryWeight.RoomHole && lines[other].Weight == BoundaryWeight.RoomHole;
            return (bothRoomHoles || sets[i].Overlaps(sets[other]) || rooms[i].Overlaps(rooms[other]))
                && DimensionAnalysis.AreNeighboringChains(lines[i], lines[other])
                && HasComparableOverlap(lines[i], lines[other]);
        }
    }
}
