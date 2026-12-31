using System.Globalization;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Settings;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Selection;

// Правила DimStep.Dimensions: сравнимость цепочек, дубли граней и сегментов, комбинированный счёт,
// уникальные пролёты и укорочение до коротких сегментов.
internal static class FaceKeepRules
{
    // Positions in the two sorted orders, including when the axes point in opposite directions.
    internal readonly record struct SegmentMatch(int Start, int End, int OtherStart, int OtherEnd);

    // Внутренняя пересекаемая грань стены, чья противоположная грань сохранена на краю цепочки
    // (или, при allowInteriorNonAuxiliary, как соседняя не-Auxiliary грань), пропуская промежуточные Grid.
    // Используется в PlanGridRemoval (пост-фильтр Auxiliary и DimStep.Planning).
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

    private static int DirectionSign(ChainFact first, ChainFact second)
        => (first.Dx * second.Dx) + (first.Dy * second.Dy) < 0 ? -1 : 1;

    internal static bool AreComparableChains(ChainFact first, ChainFact second)
    {
        if (!DimensionAnalysis.IsParallel(first, second))
        {
            return false;
        }

        double sign = DirectionSign(first, second);
        double perpMm = Math.Abs(first.PerpMm - (sign * second.PerpMm));
        bool extended = DimensionAnalysis.ShareRoom(first, second) || DimensionAnalysis.ShareElement(first, second);
        double maxPerpMm = extended ? DimensionThresholds.MergeMaxPerpMm * 2 : DimensionThresholds.MergeMaxPerpMm;
        if (perpMm > maxPerpMm + 1e-9)
        {
            return false;
        }

        double secondMin = sign > 0 ? second.AlongMinMm : -second.AlongMaxMm;
        double secondMax = sign > 0 ? second.AlongMaxMm : -second.AlongMinMm;
        double overlapMm = PlanarMath.Overlap(first.AlongMinMm, first.AlongMaxMm, secondMin, secondMax);
        double minLengthMm = Math.Min(first.LengthMm, second.LengthMm);
        return minLengthMm > 0
            && overlapMm > 0
            && overlapMm + 1e-9 >= Math.Min(DimensionThresholds.ComparableMinOverlapMm, minLengthMm);
    }

    // Взаимный 1-к-1 поиск дубля грани на DimStep.Dimensions (без проверки веса):
    // одинаковый HostId до ±30 мм вдоль и 3000 мм поперёк, либо геометрически до ±50 мм вдоль и 1500 мм поперёк.
    internal static int FindDuplicateWitnessIndex(ChainFact first, int witnessIndex, ChainFact second)
    {
        double sign = DirectionSign(first, second);
        double perpMm = Math.Abs(first.PerpMm - (sign * second.PerpMm));
        int matched = FindNearest(second, first.Witnesses[witnessIndex], sign, perpMm);
        if (matched < 0)
        {
            return -1;
        }

        return FindNearest(first, second.Witnesses[matched], sign, perpMm) == witnessIndex ? matched : -1;

        static int FindNearest(ChainFact target, WitnessFact anchor, double directionSign, double acrossMm)
        {
            double anchorAlong = anchor.AlongMm;
            int found = -1;
            bool bestSameHost = false;
            double nearest = double.PositiveInfinity;
            for (int k = 0; k < target.Witnesses.Count; k++)
            {
                WitnessFact candidate = target.Witnesses[k];
                double alongDistance = Math.Abs((directionSign * candidate.AlongMm) - anchorAlong);
                if (!FaceDuplicateRule.IsFaceDuplicate(anchor.HostId, candidate.HostId, alongDistance, acrossMm))
                {
                    continue;
                }

                bool sameHost = anchor.HostId != 0 && anchor.HostId == candidate.HostId;
                bool better = found < 0
                    || (sameHost && !bestSameHost)
                    || (sameHost == bestSameHost && alongDistance < nearest);
                if (better)
                {
                    found = k;
                    bestSameHost = sameHost;
                    nearest = alongDistance;
                }
            }

            return found;
        }
    }

    // Сопоставляет грани `line` с `other` через совпавшие сегменты (1-к-1 ±50 мм, либо группа подряд идущих
    // сегментов ≤ 500 мм против одного сегмента ±50 мм — с включением промежуточных граней).
    internal static List<SegmentMatch> CollectDuplicateSegmentMatches(
        ChainFact line,
        int[] lineOrder,
        ChainFact other,
        int[] otherOrder)
    {
        if (lineOrder.Length < 2 || otherOrder.Length < 2)
        {
            return [];
        }

        int[] otherPosByIndex = new int[other.Witnesses.Count];
        for (int q = 0; q < otherOrder.Length; q++)
        {
            otherPosByIndex[otherOrder[q]] = q;
        }

        int[] matchOtherPos = new int[lineOrder.Length];
        for (int p = 0; p < lineOrder.Length; p++)
        {
            int matchedWitness = FindDuplicateWitnessIndex(line, lineOrder[p], other);
            matchOtherPos[p] = matchedWitness >= 0 ? otherPosByIndex[matchedWitness] : -1;
        }

        var matches = new List<SegmentMatch>();

        // 1. Совпадение сегмент-к-сегменту (1-к-1) и 1-к-N-коротким на other.
        for (int p = 0; p < lineOrder.Length - 1; p++)
        {
            int q0 = matchOtherPos[p];
            int q1 = matchOtherPos[p + 1];
            int diff = Math.Abs(q1 - q0);
            if (q0 < 0 || q1 < 0 || diff == 0)
            {
                continue;
            }

            int qMin = Math.Min(q0, q1);
            int qMax = Math.Max(q0, q1);
            bool allShort = true;
            for (int q = qMin; diff >= 2 && q < qMax && allShort; q++)
            {
                allShort = Math.Abs(other.Witnesses[otherOrder[q + 1]].AlongMm - other.Witnesses[otherOrder[q]].AlongMm)
                    <= DimensionThresholds.DuplicateShortSegmentMaxMm + 1e-9;
            }

            if (!allShort)
            {
                continue;
            }

            double lineSegLen = Math.Abs(line.Witnesses[lineOrder[p + 1]].AlongMm - line.Witnesses[lineOrder[p]].AlongMm);
            double otherSpanLen = Math.Abs(other.Witnesses[otherOrder[qMax]].AlongMm - other.Witnesses[otherOrder[qMin]].AlongMm);
            if (Math.Abs(lineSegLen - otherSpanLen) <= DimensionThresholds.FaceGeometryMm + 1e-9)
            {
                matches.Add(new SegmentMatch(p, p + 1, q0, q1));
            }
        }

        // 2. Совпадение N-коротких сегментов (≤ 500 мм каждый) на line против одного сегмента на other.
        for (int pStart = 0; pStart < lineOrder.Length - 2; pStart++)
        {
            int qStart = matchOtherPos[pStart];
            if (qStart < 0)
            {
                continue;
            }

            double firstSubLen = Math.Abs(line.Witnesses[lineOrder[pStart + 1]].AlongMm - line.Witnesses[lineOrder[pStart]].AlongMm);
            if (firstSubLen > DimensionThresholds.DuplicateShortSegmentMaxMm + 1e-9)
            {
                continue;
            }

            for (int pEnd = pStart + 2; pEnd < lineOrder.Length; pEnd++)
            {
                double lastSubLen = Math.Abs(line.Witnesses[lineOrder[pEnd]].AlongMm - line.Witnesses[lineOrder[pEnd - 1]].AlongMm);
                if (lastSubLen > DimensionThresholds.DuplicateShortSegmentMaxMm + 1e-9)
                {
                    break;
                }

                int qEnd = matchOtherPos[pEnd];
                if (qEnd < 0 || Math.Abs(qEnd - qStart) != 1)
                {
                    continue;
                }

                double lineSpanLen = Math.Abs(line.Witnesses[lineOrder[pEnd]].AlongMm - line.Witnesses[lineOrder[pStart]].AlongMm);
                double otherSegLen = Math.Abs(other.Witnesses[otherOrder[qEnd]].AlongMm - other.Witnesses[otherOrder[qStart]].AlongMm);
                if (Math.Abs(lineSpanLen - otherSegLen) <= DimensionThresholds.FaceGeometryMm + 1e-9)
                {
                    matches.Add(new SegmentMatch(pStart, pEnd, qStart, qEnd));
                }
            }
        }

        return matches;
    }

    // Пролёт длиной ≥ 1500 мм с хотя бы одной гранью Corner/WallEnd/Cross считается уникальным,
    // если нет сравнимой цепочки, полностью перекрывающей этот пролёт без:
    // - привязок по обе стороны от оси соседней линии;
    // - перекрывающих сегментов длиной < 500 мм.
    internal static bool IsUniqueConnectorSegment(
        IReadOnlyList<ChainFact?> facts,
        int piece,
        int startWitness,
        int endWitness,
        Action<string>? log = null,
        int excludedOtherIndex = -1)
    {
        if (facts[piece] is not ChainFact fact)
        {
            return false;
        }

        if (FacePriority(fact, startWitness) > FaceRank.Cross && FacePriority(fact, endWitness) > FaceRank.Cross)
        {
            return false;
        }

        double a = fact.Witnesses[startWitness].AlongMm;
        double b = fact.Witnesses[endWitness].AlongMm;
        double sMin = Math.Min(a, b);
        double sMax = Math.Max(a, b);
        double length = sMax - sMin;
        if (length < DimensionThresholds.LedgerConnectorMinMm - 1e-9)
        {
            return false;
        }

        for (int j = 0; j < facts.Count; j++)
        {
            if (j == piece || j == excludedOtherIndex || facts[j] is not ChainFact other || !AreComparableChains(fact, other) || other.Witnesses.Count < 2)
            {
                continue;
            }

            if (CleanlyCoversSpan(fact, other, sMin, sMax))
            {
                return false;
            }
        }

        log?.Invoke("connector #" + fact.TraceId + " segment " + FormatWitness(fact.Witnesses[startWitness])
            + ".." + FormatWitness(fact.Witnesses[endWitness]) + " " + FormatMillimeters(length) + ": unique, kept");
        return true;
    }

    internal static bool HasProtectedConnectorIncident(
        IReadOnlyList<ChainFact?> facts,
        int piece,
        int witnessIndex,
        int[] order,
        Action<string>? log = null)
    {
        int pos = Array.IndexOf(order, witnessIndex);
        if (pos < 0)
        {
            return false;
        }

        return (pos > 0 && IsUniqueConnectorSegment(facts, piece, order[pos - 1], order[pos], log))
            || (pos < order.Length - 1 && IsUniqueConnectorSegment(facts, piece, order[pos], order[pos + 1], log));
    }

    internal static bool BreaksUniqueConnectorSegment(IReadOnlyList<ChainFact?> allFacts, int parentIndex, int otherParentIndex, ChainFact joined)
    {
        if (allFacts[parentIndex] is not ChainFact parent || parent.Witnesses.Count < 2)
        {
            return false;
        }

        int[] parentOrder = [.. Enumerable.Range(0, parent.Witnesses.Count).OrderBy(k => parent.Witnesses[k].AlongMm)];
        double sign = DirectionSign(parent, joined);
        double[] joinedAlong = [.. joined.Witnesses.Select(w => sign * w.AlongMm).OrderBy(static x => x)];

        for (int p = 0; p < parentOrder.Length - 1; p++)
        {
            int w0 = parentOrder[p];
            int w1 = parentOrder[p + 1];
            if (!IsUniqueConnectorSegment(allFacts, parentIndex, w0, w1, excludedOtherIndex: otherParentIndex))
            {
                continue;
            }

            double sMin = parent.Witnesses[w0].AlongMm;
            double sMax = parent.Witnesses[w1].AlongMm;
            bool preserved = false;
            for (int k = 0; k < joinedAlong.Length - 1; k++)
            {
                if (Math.Abs(joinedAlong[k] - sMin) <= DimensionThresholds.FaceGeometryMm + 1e-9
                    && Math.Abs(joinedAlong[k + 1] - sMax) <= DimensionThresholds.FaceGeometryMm + 1e-9)
                {
                    preserved = true;
                    break;
                }
            }

            if (!preserved)
            {
                return true;
            }
        }

        return false;
    }

    private static bool CleanlyCoversSpan(ChainFact source, ChainFact other, double sMin, double sMax)
    {
        double sign = DirectionSign(source, other);
        (double Along, WitnessFact Witness)[] sorted =
        [
            .. other.Witnesses
                .Select(witness => (Along: sign * witness.AlongMm, Witness: witness))
                .OrderBy(static entry => entry.Along),
        ];

        int kStart = Array.FindLastIndex(sorted, entry => entry.Along <= sMin + DimensionThresholds.FaceGeometryMm + 1e-9);
        int kEnd = Array.FindIndex(sorted, entry => entry.Along >= sMax - DimensionThresholds.FaceGeometryMm - 1e-9);

        if (kStart < 0 || kEnd <= kStart)
        {
            return false;
        }

        for (int k = kStart; k < kEnd; k++)
        {
            if (sorted[k + 1].Along - sorted[k].Along < DimensionThresholds.DuplicateShortSegmentMaxMm - 1e-9)
            {
                return false;
            }
        }

        bool hasNegSide = false;
        bool hasPosSide = false;
        for (int k = kStart; k <= kEnd; k++)
        {
            WitnessFact witness = sorted[k].Witness;
            if (witness.PerpMaxMm < other.PerpMm - 1e-6)
            {
                hasNegSide = true;
            }

            if (witness.PerpMinMm > other.PerpMm + 1e-6)
            {
                hasPosSide = true;
            }

            if (hasNegSide && hasPosSide)
            {
                return false;
            }
        }

        return true;
    }

    internal static bool HasOnlyShortSegments(ChainFact fact, int[] order)
    {
        if (order.Length < 2)
        {
            return true;
        }

        for (int p = 0; p < order.Length - 1; p++)
        {
            double len = fact.Witnesses[order[p + 1]].AlongMm - fact.Witnesses[order[p]].AlongMm;
            if (len > DimensionThresholds.RetainedMaxShortSegmentMm + 1e-9)
            {
                return false;
            }
        }

        return true;
    }

    internal enum ComparisonBasis { Score, Shift, Perimeter }

    internal readonly record struct WitnessPriority(FaceRank Rank, double Score);

    internal readonly record struct WitnessComparison(WitnessPriority First, WitnessPriority Second, int Result, ComparisonBasis Basis);

    // Result > 0 — первая грань, < 0 — вторая, 0 — равенство.
    internal static WitnessComparison CompareWitnessPriority(ChainFact first, int a, ChainFact second, int b)
    {
        WitnessPriority left = WitnessScore(first, a);
        WitnessPriority right = WitnessScore(second, b);
        if (first.IsPerimeter != second.IsPerimeter)
        {
            return new(left, right, first.IsPerimeter ? 1 : -1, ComparisonBasis.Perimeter);
        }

        double diff = left.Score - right.Score;
        bool useShift = diff == 0 || Math.Abs(diff) < DimensionThresholds.DimLineScoreTieShare;
        int result = useShift ? first.ShiftScore.CompareTo(second.ShiftScore) : left.Score.CompareTo(right.Score);
        ComparisonBasis basis = useShift ? ComparisonBasis.Shift : ComparisonBasis.Score;
        return new(left, right, result, basis);
    }

    internal static WitnessPriority WitnessScore(ChainFact chain, int index)
    {
        WitnessFact face = chain.Witnesses[index];
        double distanceMm = Math.Max(0, Math.Max(face.PerpMinMm - chain.PerpMm, chain.PerpMm - face.PerpMaxMm));
        FaceRank rank = FacePriority(chain, index);
        // Счёт цепочки (±1) весит втрое больше счёта грани (±1/3), как до перехода на шкалу [-1, +1].
        return new(rank, chain.Score!.Value.Total + FaceScore(rank, distanceMm, face.ElementWeight) / 3.0);
    }

    private const double FaceNearMm = 150;
    private const double FaceFarMm = 1500;

    // Единый счёт грани для всех шагов на шкале [-1, +1]: среднее из ранга (−1…+1), близости к линии (FaceNearMm и ближе +1, FaceFarMm и дальше −1) и веса элемента (−1…+1).
    // NormalizeRange ограничивает расстояние, поэтому double.MaxValue (неизвестное расстояние) даёт худшую близость.
    internal static double FaceScore(FaceRank rank, double distanceMm, BoundaryWeight weight)
        => (FaceRankScore(rank) + 1 - 2 * DimLineScore.NormalizeRange(distanceMm, FaceNearMm, FaceFarMm) + DimLineScore.WeightShare(weight)) / 3.0;

    private static double FaceRankScore(FaceRank rank) => rank switch
    {
        FaceRank.Corner => 1.0,
        FaceRank.Cross => 0.5,
        FaceRank.WallEnd => 0.0,
        FaceRank.Inner => -0.5,
        FaceRank.End => -1.0,
        _ => 0.0,
    };

    // Ранг грани по приоритету: меньше — важнее.
    internal enum FaceRank
    {
        Corner = 1, // угол помещения
        WallEnd = 2, // грань в торце стены (WitnessHost.Along)
        Cross = 3, // грань поперечной стены (измеренная стена с >= 2 гранями)
        Inner = 4, // любая внутренняя грань в середине цепочки
        End = 5, // конечная (начало/конец цепочки)
    }

    internal static FaceRank FacePriority(ChainFact chain, int index)
    {
        WitnessFact witness = chain.Witnesses[index];
        bool measuredWall = witness.Host == WitnessHost.Crossing && chain.Witnesses.Any(other => other.Host == WitnessHost.Crossing
            && other.HostId == witness.HostId && Math.Abs(other.AlongMm - witness.AlongMm) > DimensionThresholds.CornerJoinMm);
        return RankOf(witness.IsCorner, witness.Host, measuredWall, DimensionAnalysis.IsEnd(chain, witness));
    }

    // Единственное правило ранга: им пользуются DimStep.Dimensions (FacePriority) и схлопывание близких граней (DimensionFacePick).
    internal static FaceRank RankOf(bool isCorner, WitnessHost host, bool isMeasuredCross, bool isEnd)
    {
        if (isCorner)
        {
            return FaceRank.Corner;
        }

        if (host == WitnessHost.Along)
        {
            return FaceRank.WallEnd;
        }

        if (isMeasuredCross)
        {
            return FaceRank.Cross;
        }

        return isEnd ? FaceRank.End : FaceRank.Inner;
    }

    internal static string FormatWitness(WitnessFact witness) => witness.HostId + "@" + FormatMillimeters(witness.AlongMm);

    private static string FormatMillimeters(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);
}
