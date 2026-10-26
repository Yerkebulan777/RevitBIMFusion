using System.Globalization;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

internal readonly record struct LedgerOwner(int Chain, int Witness);

internal static class ReferenceLedger
{
    private const double TrimTailMm = 100;

    internal sealed class Placement
    {
        private readonly bool[]?[] _landed;
        private readonly bool[] _owns;
        private readonly bool[][] _expected;
        private readonly IReadOnlyList<ChainFact> _chains;

        internal LedgerOwner?[][] Owners { get; }

        internal int[] Order { get; }

        internal Placement(IReadOnlyList<ChainFact> chains)
        {
            _chains = chains;
            Owners = AssignWitnessOwners(chains);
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

    internal static LedgerOwner?[][] AssignWitnessOwners(IReadOnlyList<ChainFact> chains)
    {
        int count = chains.Count;
        var density = new double[count];
        var alongMin = new double[count];
        var alongMax = new double[count];
        for (int i = 0; i < count; i++)
        {
            ChainFact chain = chains[i];
            density[i] = chain.Density;
            alongMin[i] = chain.AlongMinMm;
            alongMax[i] = chain.AlongMaxMm;
        }

        var neighbours = new List<int>[count];
        var owners = new LedgerOwner?[count][];
        for (int i = 0; i < count; i++)
        {
            ChainFact chain = chains[i];
            neighbours[i] = [];
            for (int j = 0; j < count; j++)
            {
                if (j != i && DimensionAnalysis.AreNeighboringChains(chain, chains[j]))
                {
                    neighbours[i].Add(j);
                }
            }

            IReadOnlyList<WitnessFact> witnesses = chain.Witnesses;
            var row = new LedgerOwner?[witnesses.Count];
            for (int k = 0; k < witnesses.Count; k++)
            {
                WitnessFact witness = witnesses[k];
                row[k] = PerimeterOwner(i, witness) ?? (witness.IsCorner ? null : OwnerOf(i, neighbours[i], witness));
            }

            owners[i] = row;
        }

        var covered = new bool[count];
        for (int i = 0; i < count; i++)
        {
            int cover = FindCoveringChain(i, neighbours[i]);
            if (cover < 0)
            {
                continue;
            }

            covered[i] = true;
            IReadOnlyList<WitnessFact> witnesses = chains[i].Witnesses;
            for (int k = 0; k < witnesses.Count; k++)
            {
                owners[i][k] = new LedgerOwner(cover, DimensionAnalysis.FindWitnessIndex(chains[cover], witnesses[k].AlongMm));
            }
        }

        for (int i = 0; i < count; i++)
        {
            for (int k = 0; k < owners[i].Length; k++)
            {
                if (!covered[i] && owners[i][k] is LedgerOwner owner && covered[owner.Chain])
                {
                    owners[i][k] = null;
                }
            }
        }

        RemoveCycles(owners);
        return owners;

        int FindCoveringChain(int i, List<int> neighbours)
        {
            ChainFact chain = chains[i];
            if (chain.Witnesses.Count < 2)
            {
                return -1;
            }

            int best = -1;
            foreach (int j in neighbours)
            {
                ChainFact other = chains[j];
                if (chain.IsPerimeter && !other.IsPerimeter)
                {
                    continue;
                }

                int shared = chain.Witnesses.Count(witness => IsWitnessCovered(witness, other));
                if (shared > 0 && IsProtectedFrom(chain, other))
                {
                    return -1;
                }

                if (shared < chain.Witnesses.Count
                    || (other.Witnesses.Count == shared && !DimensionAnalysis.HasLowerPriority(chain, density[i], other, density[j])))
                {
                    continue;
                }

                if (best < 0
                    || other.Witnesses.Count > chains[best].Witnesses.Count
                    || (other.Witnesses.Count == chains[best].Witnesses.Count && DimensionAnalysis.HasLowerPriority(chains[best], density[best], other, density[j])))
                {
                    best = j;
                }
            }

            return best;
        }

        bool IsEnd(int chain, WitnessFact witness) => DimensionAnalysis.IsEnd(witness, alongMin[chain], alongMax[chain]);

        // Общая грань соседних периметра и помещения остаётся у периметра, включая угловые и пересекающие.
        LedgerOwner? PerimeterOwner(int i, WitnessFact witness)
        {
            ChainFact chain = chains[i];
            if (chain.IsPerimeter)
            {
                return null;
            }

            LedgerOwner? owner = null;
            double nearest = double.PositiveInfinity;
            foreach (int j in neighbours[i])
            {
                ChainFact other = chains[j];
                int index = other.IsPerimeter
                    ? DimensionAnalysis.FindWitnessIndex(other, witness.AlongMm)
                    : -1;
                double perp = Math.Abs(chain.PerpMm - other.PerpMm);
                if (index >= 0 && perp < nearest)
                {
                    owner = new LedgerOwner(j, index);
                    nearest = perp;
                }
            }

            return owner;
        }

        LedgerOwner? OwnerOf(int i, List<int> neighbours, WitnessFact witness)
        {
            ChainFact chain = chains[i];
            LedgerOwner? owner = null;
            foreach (int j in neighbours)
            {
                ChainFact other = chains[j];
                int index = DimensionAnalysis.FindWitnessIndex(other, witness.AlongMm);
                bool originalEnd = IsEnd(i, witness);
                if (index < 0 || (chain.IsPerimeter && !other.IsPerimeter) || (originalEnd && !CoversNextWitness(other, chain, witness)))
                {
                    continue;
                }

                if (YieldsByKind(witness, other.Witnesses[index]) is bool decided)
                {
                    if (decided)
                    {
                        return new LedgerOwner(j, index);
                    }

                    continue;
                }

                if (IsProtectedFrom(chain, other))
                {
                    continue;
                }

                bool otherEnd = IsEnd(j, other.Witnesses[index]);
                bool originalGives = IsProtectedFrom(other, chain)
                    || (originalEnd && !otherEnd)
                    || (originalEnd == otherEnd && DimensionAnalysis.HasLowerPriority(chain, density[i], other, density[j]));
                if (!originalGives)
                {
                    continue;
                }

                int keeper = owner?.Chain ?? i;
                ChainFact current = chains[keeper];
                if (IsProtectedFrom(current, other))
                {
                    continue;
                }

                bool currentEnd = IsEnd(keeper, witness);
                bool gives = IsProtectedFrom(other, current)
                    || (currentEnd && !otherEnd)
                    || (currentEnd == otherEnd && DimensionAnalysis.HasLowerPriority(current, density[keeper], other, density[j]));
                if (gives)
                {
                    owner = new LedgerOwner(j, index);
                }
            }

            return owner;
        }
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
            foreach (WitnessFact witness in chain.Witnesses)
            {
                if (DimensionAnalysis.FindWitnessIndex(other, witness.AlongMm) < 0)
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

            WitnessFact[] kept = [.. chain.Witnesses.Where(witness => !IsWitnessCovered(witness, other))];
            if (kept.Length > 0)
            {
                return "face " + FormatWitness(kept[0]) + (kept[0].CrossesLine ? " crosses its own line but not the neighbor line" : " wins over neighbor grid");
            }

            if (IsProtectedFrom(chain, other))
            {
                return "protected perimeter";
            }

            if (other.Witnesses.Count == chain.Witnesses.Count
                && !DimensionAnalysis.HasLowerPriority(chain, chain.Density, other, other.Density))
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

    // Дубль грани, который ни одна из двух соседних цепочек не отдала, — с причинами, по которым он остался у обеих.
    internal static List<(int Chain, int Witness, int Other, string Reason)> DescribeKeptDuplicates(IReadOnlyList<ChainFact> chains, LedgerOwner?[][] owners)
    {
        var notes = new List<(int, int, int, string)>();
        for (int i = 0; i < chains.Count; i++)
        {
            for (int j = i + 1; j < chains.Count; j++)
            {
                ChainFact chain = chains[i];
                ChainFact other = chains[j];
                if (!DimensionAnalysis.AreNeighboringChains(chain, other))
                {
                    continue;
                }

                for (int k = 0; k < chain.Witnesses.Count; k++)
                {
                    WitnessFact witness = chain.Witnesses[k];
                    int index = DimensionAnalysis.FindWitnessIndex(other, witness.AlongMm);
                    if (index >= 0 && owners[i][k] is null && owners[j][index] is null)
                    {
                        notes.Add((i, k, j, DescribeKeptReason(chain, witness, other, other.Witnesses[index])));
                    }
                }
            }
        }

        return notes;

        static string DescribeKeptReason(ChainFact chain, WitnessFact witness, ChainFact other, WitnessFact match)
        {
            var reasons = new List<string>();
            if (witness.IsCorner || match.IsCorner)
            {
                reasons.Add("corner");
            }

            if (IsProtectedFrom(chain, other) || IsProtectedFrom(other, chain))
            {
                reasons.Add("protected perimeter");
            }

            if ((DimensionAnalysis.IsEnd(chain, witness) && !CoversNextWitness(other, chain, witness))
                || (DimensionAnalysis.IsEnd(other, match) && !CoversNextWitness(chain, other, match)))
            {
                reasons.Add("end face, neighbor does not reach next face");
            }

            return reasons.Count == 0 ? "no owner: ownership cycle or covered neighbor" : string.Join(", ", reasons);
        }
    }

    internal static string FormatWitness(WitnessFact witness) => witness.HostId + "@" + FormatMillimeters(witness.AlongMm);

    private static string FormatMillimeters(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    private static bool IsWitnessCovered(WitnessFact witness, ChainFact other)
    {
        int index = DimensionAnalysis.FindWitnessIndex(other, witness.AlongMm);
        return index >= 0 && YieldsByKind(witness, other.Witnesses[index]) != false;
    }

    // Ось Grid уступает грани стены; иначе грань, пересекающая свою линию, не уступает непересекающей. null — решает приоритет ledger.
    private static bool? YieldsByKind(WitnessFact witness, WitnessFact other)
    {
        bool grid = witness.Host == WitnessHost.Grid;
        if (grid != (other.Host == WitnessHost.Grid))
        {
            return grid;
        }

        return witness.CrossesLine == other.CrossesLine ? null : other.CrossesLine;
    }

    // Крайняя грань уступает, только если сосед покрывает соседнюю с ней грань цепочки: иначе её отрезок останется неизмеренным.
    private static bool CoversNextWitness(ChainFact owner, ChainFact chain, WitnessFact witness)
    {
        bool atStart = witness.AlongMm - chain.AlongMinMm <= chain.AlongMaxMm - witness.AlongMm;
        double[] next = [.. chain.Witnesses.Select(static found => found.AlongMm).Where(along => atStart ? along > witness.AlongMm : along < witness.AlongMm)];
        if (next.Length == 0)
        {
            return true;
        }

        double nearest = atStart ? next.Min() : next.Max();
        return owner.AlongMinMm - DimensionAnalysis.FaceDuplicateMm < nearest && nearest < owner.AlongMaxMm + DimensionAnalysis.FaceDuplicateMm;
    }

    private static bool IsProtectedFrom(ChainFact chain, ChainFact other)
        => chain.Weight == BoundaryWeight.Insulation && (chain.RoomCount == 0 || chain.RoomCount < other.RoomCount);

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
