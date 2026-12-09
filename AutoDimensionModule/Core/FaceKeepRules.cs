using System.Globalization;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

// Правила этапа 12: какая из двух цепочек оставляет повторённую грань (вес → ранг грани → счёт линии → нормаль сдвига) и когда грань защищена от снятия.
internal static class FaceKeepRules
{
    private const double MinimumComparableOverlapMm = 30;

    internal static bool IsShortenedBelowMinimum(double originalLength, double retainedLength)
        => retainedLength < originalLength && UnitManager.FootToMm(retainedLength, 9) < DimensionThresholds.RetainedLineMinLengthMm;

    // Внутренняя пересекаемая грань стены, чья противоположная грань сохранена на краю цепочки
    // (или, при allowInteriorNonAuxiliary, как соседняя не-Auxiliary грань), пропуская промежуточные Grid.
    internal static bool IsInnerFaceOfEdgeWall(
        IReadOnlyList<WitnessFact> witnesses,
        int[] order,
        int witnessIndex,
        bool allowInteriorNonAuxiliary = false)
    {
        int orderPos = Array.IndexOf(order, witnessIndex);
        if (order.Length < 3 || orderPos <= 0 || orderPos >= order.Length - 1)
        {
            return false;
        }

        WitnessFact witness = witnesses[witnessIndex];
        if (witness.Host != WitnessHost.Crossing)
        {
            return false;
        }

        if (witness.HostId != 0 && (IsSameCrossingEdge(order[0]) || IsSameCrossingEdge(order[^1])))
        {
            return true;
        }

        if (witness.ThicknessMm <= 0 || order.Count(i => witnesses[i].HostId == witness.HostId) != 1)
        {
            return false;
        }

        return MatchesKeptOpposite(-1) || MatchesKeptOpposite(1);

        bool IsSameCrossingEdge(int edgeIndex)
            => witnesses[edgeIndex].Host == WitnessHost.Crossing && witnesses[edgeIndex].HostId == witness.HostId;

        bool MatchesKeptOpposite(int step)
        {
            for (int k = orderPos + step; k >= 0 && k < order.Length; k += step)
            {
                WitnessFact other = witnesses[order[k]];
                if (other.Host == WitnessHost.Grid)
                {
                    continue;
                }

                bool keptSide = k == 0 || k == order.Length - 1
                    || (allowInteriorNonAuxiliary && other.ElementWeight != BoundaryWeight.Auxiliary);
                return keptSide && DimensionThresholds.IsWallSideGap(Math.Abs(witness.AlongMm - other.AlongMm), witness.ThicknessMm);
            }

            return false;
        }
    }

    internal static bool AreComparableChains(ChainFact first, ChainFact second)
        => DimensionAnalysis.AreNeighboringChains(first, second)
            && Math.Min(first.AlongMaxMm, second.AlongMaxMm) - Math.Max(first.AlongMinMm, second.AlongMinMm) > MinimumComparableOverlapMm;

    internal static bool IsUniqueConnectorSegment(IReadOnlyList<ChainFact> facts, int piece, int from, bool fromStart, Action<string> log, int[] order)
    {
        ChainFact fact = facts[piece];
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
            if (inRange && similar is null)
            {
                log("connector #" + fact.TraceId + " " + FormatWitness(fact.Witnesses[from]) + " segment " + FormatWitness(fact.Witnesses[current]) + ".." + FormatWitness(fact.Witnesses[to]) + " " + FormatMillimeters(length)
                    + ": unique, kept");
                return true;
            }

            return false;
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
}
