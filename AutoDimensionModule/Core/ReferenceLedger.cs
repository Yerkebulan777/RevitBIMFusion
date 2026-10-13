using System.Globalization;

namespace AutoDimensionModule.Core;

// Грань Witness цепочки Chain (индексы во входном списке).
internal readonly record struct LedgerOwner(int Chain, int Witness);

/// <summary>
/// Позиция грани — у одной цепочки. До NewDimension, по правилам дублей шага 15 (Docs/AutoDimension-Analysis.md#дубли-привязок).
/// Торцы цепочки остаются у неё — габарит помещения не теряется. Периметр комнате не отдаёт: проёмы наружных стен — за ним.
/// Иначе общая внутренняя грань уходит к цепочке, у которой она торец, затем — где тексту больше места (DimensionAnalysis.Weaker).
/// Грани пересекаемого элемента остаются у своей линии; грань через обе линии — у обеих.
/// </summary>
internal static class ReferenceLedger
{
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

            Order = [.. Enumerable.Range(0, chains.Count)
                .OrderBy(i => chains[i].IsPerimeter ? 0 : Math.Abs(chains[i].Dx) >= Math.Abs(chains[i].Dy) ? 1 : 2)
                .ThenBy(i => gives[i]).ThenBy(i => density[i]).ThenBy(static i => i)];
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
                row[k] = witness.CrossesLine || IsEnd(i, witness) ? null : OwnerOf(i, neighbours, witness);
            }

            owners[i] = row;
        }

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
                if (index < 0 || (chain.IsPerimeter && !other.IsPerimeter) || DimensionAnalysis.CrossesBoth(witness, chain, other))
                {
                    continue;
                }

                if (IsEnd(j, other.Witnesses[index]))
                {
                    return new LedgerOwner(j, index);
                }

                int keeper = owner?.Chain ?? i;
                if (DimensionAnalysis.Weaker(chains[keeper], density[keeper], other, density[j]))
                {
                    owner = new LedgerOwner(j, index);
                }
            }

            return owner;
        }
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
