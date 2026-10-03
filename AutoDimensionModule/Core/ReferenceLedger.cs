using System.Globalization;

namespace AutoDimensionModule.Core;

// Грань Witness цепочки Chain (индексы во входном списке).
internal readonly record struct LedgerOwner(int Chain, int Witness);

/// <summary>
/// Позиция грани — у одной цепочки. До NewDimension, по правилам дублей шага 14 (Docs/AutoDimension-Analysis.md#дубли-привязок).
/// Торцы цепочки остаются у неё — габарит помещения не теряется. Периметр комнате не отдаёт: проёмы наружных стен — за ним.
/// Иначе общая внутренняя грань уходит к цепочке, у которой она торец, затем — где тексту больше места (DimensionAnalysis.Weaker).
/// Грань через обе линии остаётся у обеих.
/// </summary>
internal static class ReferenceLedger
{
    // owners[i][k] — кому цепочка i отдаёт грань k; null — оставляет.
    internal static LedgerOwner?[][] Assign(IReadOnlyList<ChainFact> chains)
    {
        // ρ и торцы — LINQ по граням и подписям: один раз на цепочку, не на каждую пару граней.
        double[] density = [.. chains.Select(static chain => chain.Density)];
        double[] alongMin = [.. chains.Select(static chain => chain.AlongMinMm)];
        double[] alongMax = [.. chains.Select(static chain => chain.AlongMaxMm)];
        var owners = new LedgerOwner?[chains.Count][];
        for (int i = 0; i < chains.Count; i++)
        {
            ChainFact chain = chains[i];
            int[] neighbours = [.. Enumerable.Range(0, chains.Count).Where(j => j != i && DimensionAnalysis.AreNeighbours(chain, chains[j]))];
            owners[i] = [.. chain.Witnesses.Select(witness => IsEnd(i, witness) ? null : OwnerOf(i, neighbours, witness))];
        }

        return owners;

        bool IsEnd(int chain, WitnessFact witness) => DimensionAnalysis.IsEnd(witness, alongMin[chain], alongMax[chain]);

        LedgerOwner? OwnerOf(int i, int[] neighbours, WitnessFact witness)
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

}
