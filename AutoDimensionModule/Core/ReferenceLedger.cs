using System.Globalization;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Core;

// Грань Witness цепочки Chain (индексы во входном списке).
internal readonly record struct LedgerOwner(int Chain, int Witness);

// Отбор общей грани перед NewDimension; те же правила использует анализ 16.
// Углы, пересечение и защита Insulation важнее крайности, веса и места для текста.
internal static class ReferenceLedger
{
    private const double TrimTailMm = 100;

    // Один цикл размещения: назначение ещё не означает, что грань встала у владельца.
    internal sealed class Placement
    {
        private readonly bool[]?[] _landed;
        private readonly bool[] _owns;

        internal LedgerOwner?[][] Owners { get; }

        internal int[] Order { get; }

        internal Placement(IReadOnlyList<ChainFact> chains)
        {
            Owners = Assign(chains);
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

                density[i] = DimensionReferenceDensity.Measure(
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
                // Обмен разными гранями может быть взаимным: без подтверждения дубль сохраняется.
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
        }

        internal bool IsOwner(int chain) => _owns[chain];

        // Без подтверждения владельца грань остаётся: дубль лучше потери.
        internal bool[] Keep(int chain)
            => [.. Owners[chain].Select(owner => owner is not LedgerOwner found || _landed[found.Chain]?[found.Witness] != true)];

        internal void Confirm(int chain, bool[] landed)
        {
            if (landed.Length != Owners[chain].Length)
            {
                throw new ArgumentException("Число подтверждений не совпадает с числом граней цепочки.", nameof(landed));
            }

            _landed[chain] = (bool[])landed.Clone();
        }
    }

    // owners[i][k] — кому цепочка i отдаёт грань k; null — оставляет.
    internal static LedgerOwner?[][] Assign(IReadOnlyList<ChainFact> chains)
    {
        // Плотность и торцы — один раз на цепочку, не на каждую пару граней.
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

        var owners = new LedgerOwner?[count][];
        for (int i = 0; i < count; i++)
        {
            ChainFact chain = chains[i];
            var neighbours = new List<int>();
            for (int j = 0; j < count; j++)
            {
                if (j != i && DimensionAnalysis.AreNeighbours(chain, chains[j]))
                {
                    neighbours.Add(j);
                }
            }

            IReadOnlyList<WitnessFact> witnesses = chain.Witnesses;
            var row = new LedgerOwner?[witnesses.Count];
            for (int k = 0; k < witnesses.Count; k++)
            {
                WitnessFact witness = witnesses[k];
                row[k] = witness.IsCorner || witness.CrossesLine ? null : OwnerOf(i, neighbours, witness);
            }

            owners[i] = row;
        }

        RemoveCycles(owners);
        return owners;

        bool IsEnd(int chain, WitnessFact witness) => DimensionAnalysis.IsEnd(witness, alongMin[chain], alongMax[chain]);

        LedgerOwner? OwnerOf(int i, List<int> neighbours, WitnessFact witness)
        {
            ChainFact chain = chains[i];
            LedgerOwner? owner = null;
            foreach (int j in neighbours)
            {
                ChainFact other = chains[j];
                int index = DimensionAnalysis.WitnessIndex(other, witness.AlongMm, witness.HostId);
                if (index < 0 || DimensionAnalysis.CrossesBoth(witness, chain, other))
                {
                    continue;
                }

                if (other.Witnesses[index].CrossesLine)
                {
                    return new LedgerOwner(j, index);
                }

                if (Protected(chain, other))
                {
                    continue;
                }

                bool originalEnd = IsEnd(i, witness);
                bool otherEnd = IsEnd(j, other.Witnesses[index]);
                bool originalGives = Protected(other, chain)
                    || (originalEnd && !otherEnd)
                    || (!originalEnd && !otherEnd && DimensionAnalysis.Weaker(chain, density[i], other, density[j]));
                if (!originalGives)
                {
                    continue;
                }

                int keeper = owner?.Chain ?? i;
                ChainFact current = chains[keeper];
                if (Protected(current, other))
                {
                    continue;
                }

                bool currentEnd = IsEnd(keeper, witness);
                bool gives = Protected(other, current)
                    || (currentEnd && !otherEnd)
                    || (!currentEnd && !otherEnd && DimensionAnalysis.Weaker(current, density[keeper], other, density[j]));
                if (gives)
                {
                    owner = new LedgerOwner(j, index);
                }
            }

            return owner;
        }
    }

    private static bool Protected(ChainFact chain, ChainFact other)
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
                        // При противоречии правил сохраняем спорную грань у всех участников цикла.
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

    internal static (double MinMm, double MaxMm)? Trim(ChainFact chain, bool[] keep, double minMm, double maxMm)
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

    // Подписи до раскладки: сегмент между соседними гранями, ширина рамки по числу цифр значения в мм.
    internal static List<LabelFact> Labels(IReadOnlyList<WitnessFact> witnesses, Func<int, double> widthMm, double heightMm)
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

    // counts[i] — сколько различных граней линии i есть ещё хотя бы у одной линии с общим Id.
    // partners[i] — индексы таких линий без повторов. Ключ грани — stable representation.
    internal static (int[] Counts, int[][] Partners) CountSharedDuplicates(
        IReadOnlyList<long[]> ids,
        IReadOnlyList<string[]> faces)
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
                    if (other != i && sets[i].Overlaps(sets[other]))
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
    }
}
