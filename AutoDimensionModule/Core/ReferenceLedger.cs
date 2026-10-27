using System.Globalization;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal readonly record struct LedgerOwner(int Chain, int Witness);

// Почему грань не отдана соседу; пишется ledger в момент решения.
internal enum KeepReason
{
    Stronger,
    Perimeter,
    EndNotCovered,
    Kind,
    UnknownScore,
    Cycle,
}

// Дубль грани, оставшийся у обеих соседних цепочек, и причина с каждой стороны.
internal readonly record struct KeptDuplicate(int Chain, int Witness, int Other, KeepReason Own, KeepReason Neighbor);

internal static class ReferenceLedger
{
    internal sealed record LedgerPiece(int Chain, int[] References);

    internal sealed record SegmentPlan(LedgerPiece[] Pieces, (int Chain, int Other, string Reason)[] Issues, int RemovedSegments)
    {
        internal int QualityEvaluations { get; init; }
    }

    private sealed record SegmentStar(int Piece, (int Chain, int Edge) Owner, (int Chain, int Edge)[] Members, double Score, double Normal, bool Preferred, bool Disputed, bool Conflicting, string Key);

    private sealed record SegmentBatch(SegmentStar[] Stars, (int Chain, int Edge)[] Removed, string Key);

    private readonly record struct SegmentCandidate(int Chain, int Start, int End);

    private const double TrimTailMm = 100;

    internal sealed class Placement
    {
        private readonly bool[]?[] _landed;
        private readonly bool[] _owns;
        private readonly bool[][] _expected;
        private readonly IReadOnlyList<ChainFact> _chains;
        private readonly Dictionary<(int Chain, int Witness, int Other), KeepReason> _reasons;

        internal LedgerOwner?[][] Owners { get; }

        internal int[] Order { get; }

        internal Placement(IReadOnlyList<ChainFact> chains)
        {
            _chains = chains;
            (Owners, _reasons) = Assign(chains);
            _landed = new bool[]?[chains.Count];
            _owns = new bool[chains.Count];
            var gives = new bool[chains.Count];
            var density = new double[chains.Count];
            for (int i = 0; i < chains.Count; i++)
            {
                foreach (LedgerOwner? owner in Owners[i])
                {
                    if (owner is LedgerOwner found)
                    {
                        gives[i] = true;
                        _owns[found.Chain] = true;
                    }
                }

                density[i] = DimensionReferenceDensity.MeasureSpacing(
                    [.. chains[i].Witnesses.Where((_, k) => Owners[i][k] is null).Select(static witness => witness.AlongMm)]).StepMm;
            }

            List<int> pending = [.. Enumerable.Range(0, chains.Count)
                .OrderBy(i => chains[i].IsPerimeter ? 0 : Math.Abs(chains[i].Dx) >= Math.Abs(chains[i].Dy) ? 1 : 2)
                .ThenBy(i => gives[i]).ThenBy(i => density[i])];
            var ordered = new bool[chains.Count];
            var order = new List<int>(chains.Count);
            while (pending.Count > 0)
            {
                int position = pending.FindIndex(i => Owners[i].All(owner => owner is not LedgerOwner found || ordered[found.Chain]));
                if (position < 0)
                {
                    position = 0;
                }

                int index = pending[position];
                order.Add(index);
                ordered[index] = true;
                pending.RemoveAt(position);
            }

            Order = [.. order];
            _expected = new bool[chains.Count][];
            var expectedLanded = new bool[]?[chains.Count];
            foreach (int chain in Order)
            {
                bool[] keep = ExcludeRedundantGridOnlyReferences(chain, [.. Owners[chain].Select(owner => owner is not LedgerOwner found || expectedLanded[found.Chain]?[found.Witness] != true)]);
                _expected[chain] = keep;
                expectedLanded[chain] = keep.Count(static kept => kept) >= 2 ? keep : null;
            }
        }

        internal bool IsOwner(int chain) => _owns[chain];

        // Дубли граней, которые ни одна из двух соседних цепочек не отдала, с записанными при назначении причинами.
        internal List<KeptDuplicate> DescribeKeptDuplicates()
        {
            var kept = new List<KeptDuplicate>();
            for (int i = 0; i < _chains.Count; i++)
            {
                ChainFact chain = _chains[i];
                for (int j = i + 1; j < _chains.Count; j++)
                {
                    if (!DimensionAnalysis.AreNeighboringChains(chain, _chains[j]))
                    {
                        continue;
                    }

                    for (int k = 0; k < chain.Witnesses.Count; k++)
                    {
                        int index = DimensionAnalysis.FindDuplicateIndex(chain, k, _chains[j]);
                        if (index >= 0 && Owners[i][k] is null && Owners[j][index] is null
                            && _reasons.TryGetValue((i, k, j), out KeepReason own) && _reasons.TryGetValue((j, index, i), out KeepReason neighbor))
                        {
                            kept.Add(new KeptDuplicate(i, k, j, own, neighbor));
                        }
                    }
                }
            }

            return kept;
        }

        internal bool[] GetRetainedReferences(int chain, out bool gridOnly)
        {
            bool[] keep = [.. Owners[chain].Select(owner => owner is not LedgerOwner found || _landed[found.Chain]?[found.Witness] != true)];
            gridOnly = IsRedundantGridOnlyChain(chain, keep);
            return gridOnly ? new bool[keep.Length] : keep;
        }

        internal bool[] GetRetainedReferences(int chain) => GetRetainedReferences(chain, out _);

        // Остались только оси, и эту пару осей меряет цепочка со своими гранями: Revit такой размер отвергает (#30), а нового он не даёт.
        // shortcut: соседа проверяем по всем его граням, а не по оставшимся после ledger; уточнить, если пара осей пропадёт с чертежа.
        private bool IsRedundantGridOnlyChain(int chain, bool[] keep)
        {
            long[] grids = [.. _chains[chain].Witnesses.Where((witness, k) => keep[k] && witness.Host == WitnessHost.Grid).Select(static witness => witness.HostId).Distinct()];
            return keep.Count(static kept => kept) >= 2
                && grids.Length >= 2
                && _chains[chain].Witnesses.Where((_, k) => keep[k]).All(static witness => witness.Host == WitnessHost.Grid)
                && _chains.Where((_, j) => j != chain).Any(other => other.Witnesses.Any(static witness => witness.Host != WitnessHost.Grid)
                    && grids.All(grid => other.Witnesses.Any(witness => witness.HostId == grid)));
        }

        private bool[] ExcludeRedundantGridOnlyReferences(int chain, bool[] keep) => IsRedundantGridOnlyChain(chain, keep) ? new bool[keep.Length] : keep;

        internal bool[] GetExpectedReferences(int chain) => (bool[])_expected[chain].Clone();

        internal void ConfirmAcceptedReferences(int chain, bool[] landed)
        {
            if (landed.Length != Owners[chain].Length)
            {
                throw new ArgumentException("Число подтверждений не совпадает с числом граней цепочки.", nameof(landed));
            }

            _landed[chain] = (bool[])landed.Clone();
        }
    }

    internal static LedgerOwner?[][] AssignWitnessOwners(IReadOnlyList<ChainFact> chains) => Assign(chains).Owners;

    internal static SegmentPlan BuildSegments(IReadOnlyList<ChainFact> chains, Func<int, int[], IReadOnlyList<LedgerPiece>, DimLineScore?> scorePiece,
        Func<IReadOnlyList<LedgerPiece>, PlanKey?>? evaluateResult = null)
    {
        int[][] order = [.. chains.Select(chain => Enumerable.Range(0, chain.Witnesses.Count).OrderBy(i => chain.Witnesses[i].AlongMm).ToArray())];
        bool[][] active = [.. order.Select(indices => Enumerable.Repeat(true, Math.Max(0, indices.Length - 1)).ToArray())];
        var locked = new HashSet<(int Chain, int Edge)>();
        int removed = 0;
        int qualityEvaluations = 0;
        while (true)
        {
            LedgerPiece[] pieces = BuildPieces();
            ChainFact[] facts = BuildFacts(pieces, recalculate: true);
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
                        if (i == j || pieces[i].Chain == pieces[j].Chain || !DimensionAnalysis.AreNeighboringChains(facts[i], facts[j]))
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
            foreach (SegmentBatch contender in batches)
            {
                foreach (var member in contender.Removed)
                {
                    active[member.Chain][member.Edge] = false;
                }
                try
                {
                    LedgerPiece[] trial = BuildPieces();
                    ChainFact[] trialFacts = BuildFacts(trial, recalculate: true);
                    if (!PreservesMeasurements(trial, trialFacts))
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
                        quality = evaluateResult?.Invoke(trial);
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
            if (unknown || best is null)
            {
                foreach (string[] chainReasons in reasons)
                {
                    for (int edge = 0; edge < chainReasons.Length; edge++)
                    {
                        chainReasons[edge] = unknown ? "result quality unavailable" : "no safe retained owner";
                    }
                }
                return Finish();
            }
            foreach (SegmentStar owner in best.Stars)
            {
                locked.Add(owner.Owner);
            }
            foreach (var member in best.Removed)
            {
                active[member.Chain][member.Edge] = false;
                removed++;
            }

            (int Chain, int Edge) OriginalEdge(int piece, int edge) =>
                (pieces[piece].Chain, Array.IndexOf(order[pieces[piece].Chain], pieces[piece].References[edge]));

            SegmentPlan Finish()
            {
                // Native callbacks also populate the score map used to materialize returned pieces.
                facts = BuildFacts(pieces, recalculate: true);
                return new SegmentPlan(pieces, DescribeRemaining(pieces, facts, reasons), removed) { QualityEvaluations = qualityEvaluations };
            }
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

            return OrderPieces(chains, pieces);
        }

        ChainFact[] BuildFacts(LedgerPiece[] pieces, bool recalculate)
            => [.. pieces.Select(piece => chains[piece.Chain] with
            {
                Witnesses = [.. piece.References.Select(reference => chains[piece.Chain].Witnesses[reference])],
                Score = recalculate ? scorePiece(piece.Chain, (int[])piece.References.Clone(), pieces) : chains[piece.Chain].Score,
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
                        covered = DimensionAnalysis.AreNeighboringChains(chains[chain], facts[i])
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
                    if (pieces[i].Chain == pieces[j].Chain || !DimensionAnalysis.AreNeighboringChains(facts[i], facts[j]))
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
                    if (i == j || !DimensionAnalysis.AreNeighboringChains(chains[i], chains[j]))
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

    // Причина, по которой грань не отдана соседу, пишется в момент решения: ключ — (цепочка, грань, сосед).
    private static (LedgerOwner?[][] Owners, Dictionary<(int Chain, int Witness, int Other), KeepReason> Reasons) Assign(IReadOnlyList<ChainFact> chains)
    {
        int count = chains.Count;
        var reasons = new Dictionary<(int, int, int), KeepReason>();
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
                if (j != i && DimensionAnalysis.AreNeighboringChains(chains[i], chains[j]))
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

        RemoveCycles(owners, reasons);
        return (owners, reasons);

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
                    reasons[(i, k, j)] = KeepReason.EndNotCovered;
                    continue;
                }

                candidates.Add(new LedgerOwner(j, index));
            }

            bool wall = candidates.Any(owner => chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid);
            bool perimeter = candidates.Any(owner => (!wall || chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid) && chains[owner.Chain].IsPerimeter);
            if (candidates.Any(owner => HasPriority(owner) && chains[owner.Chain].Score is null))
            {
                foreach (LedgerOwner candidate in candidates)
                {
                    if (candidate.Chain != i)
                    {
                        reasons[(i, k, candidate.Chain)] = KeepReason.UnknownScore;
                    }
                }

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

            foreach (LedgerOwner candidate in candidates)
            {
                if (candidate.Chain == i)
                {
                    continue;
                }

                reasons[(i, k, candidate.Chain)] = wall && witness.Host == WitnessHost.Grid ? KeepReason.Kind
                    : chain.IsPerimeter && !chains[candidate.Chain].IsPerimeter ? KeepReason.Perimeter : KeepReason.Stronger;
            }

            return selected is { } found && found.Chain != i ? found : null;

            bool HasPriority(LedgerOwner owner) => (!wall || chains[owner.Chain].Witnesses[owner.Witness].Host != WitnessHost.Grid)
                && (!perimeter || chains[owner.Chain].IsPerimeter);

            double Value(LedgerOwner owner) => scores[owner.Chain] + (wholeChain ? 0 : FaceScore(chains[owner.Chain], owner.Witness));
        }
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

    internal static List<(int Chain, int Other, string Verdict)> DescribeChainCoverage(IReadOnlyList<ChainFact> chains)
    {
        var notes = new List<(int, int, string)>();
        for (int i = 0; i < chains.Count; i++)
        {
            ChainFact chain = chains[i];
            for (int j = 0; j < chains.Count; j++)
            {
                ChainFact other = chains[j];
                if (j == i || chain.Witnesses.Count < 2 || other.Witnesses.Count < chain.Witnesses.Count || !DimensionAnalysis.IsParallel(chain, other)
                    || !chain.Witnesses.All(witness => other.Witnesses.Any(found => found.HostId == witness.HostId)))
                {
                    continue;
                }

                notes.Add((i, j, DescribeCoverageDecision(chain, other)));
            }
        }

        return notes;

        static string DescribeCoverageDecision(ChainFact chain, ChainFact other)
        {
            for (int k = 0; k < chain.Witnesses.Count; k++)
            {
                WitnessFact witness = chain.Witnesses[k];
                if (DimensionAnalysis.FindDuplicateIndex(chain, k, other) < 0)
                {
                    WitnessFact near = other.Witnesses.Where(found => found.HostId == witness.HostId)
                        .OrderBy(found => Math.Abs(found.AlongMm - witness.AlongMm)).First();
                    return "face " + FormatWitness(witness) + " at neighbor shifted along by " + FormatMillimeters(near.AlongMm - witness.AlongMm) + " mm, across "
                        + FormatMillimeters(Math.Abs(chain.PerpMm - other.PerpMm)) + " mm" + (DimensionAnalysis.AreNeighboringChains(chain, other) ? "" : ", not a neighbor")
                        + "; own: " + DescribeWitnessSide(chain, witness) + "; neighbor: " + DescribeWitnessSide(other, near);
                }
            }

            if (!DimensionAnalysis.AreNeighboringChains(chain, other))
            {
                return "not a neighbor: across " + FormatMillimeters(Math.Abs(chain.PerpMm - other.PerpMm)) + " mm";
            }

            WitnessFact[] kept = [.. chain.Witnesses.Where((_, k) => !IsWitnessCovered(chain, k, other))];
            if (kept.Length > 0)
            {
                return "face " + FormatWitness(kept[0]) + (kept[0].CrossesLine ? " crosses its own line but not the neighbor line" : " wins over neighbor grid");
            }

            if (DimLineScore.Compare(chain.Score ?? default, other.Score ?? default) >= 0)
            {
                return "same sets, chain is stronger";
            }

            return "covered";
        }

        // По линии, протяжённости грани поперёк и помещению видно, с какой стороны стены грань.
        static string DescribeWitnessSide(ChainFact chain, WitnessFact witness)
            => "line " + FormatMillimeters(chain.PerpMm) + ", face across " + FormatMillimeters(witness.PerpMinMm) + ".." + FormatMillimeters(witness.PerpMaxMm)
                + (witness.CrossesLine ? ", crosses line" : "") + (witness.IsCorner ? ", corner" : "")
                + (chain.Room.Length == 0 ? "" : ", room " + chain.Room);
    }

    internal static string Describe(KeepReason reason) => reason switch
    {
        KeepReason.Stronger => "stronger by priority",
        KeepReason.Perimeter => "perimeter keeps its faces",
        KeepReason.EndNotCovered => "end face, neighbor does not reach next face",
        KeepReason.Kind => "crossing or wall face beats grid",
        KeepReason.UnknownScore => "line score unavailable",
        KeepReason.Cycle => "ownership cycle",
        _ => reason.ToString(),
    };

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

    private static void RemoveCycles(LedgerOwner?[][] owners, Dictionary<(int Chain, int Witness, int Other), KeepReason> reasons)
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
                            reasons[(member.Chain, member.Witness, owners[member.Chain][member.Witness]!.Value.Chain)] = KeepReason.Cycle;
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

    internal static (int[] Counts, int[][] Partners) CountSharedDuplicates(IReadOnlyList<long[]> ids, IReadOnlyList<string[]> faces, IReadOnlyList<DimLine> lines)
    {
        var byFace = new Dictionary<string, List<int>>();
        for (int i = 0; i < faces.Count; i++)
        {
            foreach (string key in faces[i].Distinct())
            {
                if (key.Length == 0)
                {
                    continue;
                }

                if (!byFace.TryGetValue(key, out List<int>? owners))
                {
                    owners = [];
                    byFace[key] = owners;
                }

                owners.Add(i);
            }
        }

        HashSet<long>[] sets = [.. ids.Select(static row => new HashSet<long>(row))];
        var sharedPairs = new Dictionary<(int, int), bool>();
        var counts = new int[faces.Count];
        var partnerSets = new HashSet<int>?[faces.Count];
        for (int i = 0; i < faces.Count; i++)
        {
            foreach (string key in faces[i].Distinct())
            {
                if (!byFace.TryGetValue(key, out List<int>? owners))
                {
                    continue;
                }

                bool shared = false;
                foreach (int other in owners)
                {
                    if (other != i && SharesUsableReferences(i, other))
                    {
                        HashSet<int> partners = partnerSets[i] ??= [];
                        _ = partners.Add(other);
                        shared = true;
                    }
                }

                if (shared)
                {
                    counts[i]++;
                }
            }
        }

        return (counts, [.. partnerSets.Select(static set => set is null ? [] : set.ToArray())]);

        bool SharesUsableReferences(int i, int other)
        {
            var pair = i < other ? (i, other) : (other, i);
            if (!sharedPairs.TryGetValue(pair, out bool shared))
            {
                shared = DimensionAnalysis.AreNeighboringChains(lines[i], lines[other]) && sets[i].Overlaps(sets[other]);
                sharedPairs.Add(pair, shared);
            }

            return shared;
        }
    }
}
