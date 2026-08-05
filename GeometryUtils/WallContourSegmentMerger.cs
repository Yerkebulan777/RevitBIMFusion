namespace GeometryUtils;

/// <summary>Сливает коллинеарные осевые участки и цепочки хорд одного источника.</summary>
public static class WallContourSegmentMerger
{
    /// <param name="maxPerpendicularGap">Max |Δperp| от опорного сегмента слоя.</param>
    /// <param name="maxAxialGap">Max зазор проекций вдоль оси (мост через колонну).</param>
    public static IReadOnlyList<WallContourSourceSegment> MergeCollinearOverlapping(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxPerpendicularGap,
        double maxAxialGap,
        double tolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count <= 1)
        {
            return segments;
        }

        var result = new List<WallContourSourceSegment>(segments.Count);
        var buckets = new Dictionary<long, List<WallContourSourceSegment>>();

        foreach (WallContourSourceSegment segment in segments)
        {
            long key = GetDirectionKey(segment.WallDirection);
            if (!buckets.TryGetValue(key, out List<WallContourSourceSegment>? bucket))
            {
                bucket = [];
                buckets[key] = bucket;
            }

            bucket.Add(segment);
        }

        foreach (List<WallContourSourceSegment> bucket in buckets.Values)
        {
            MergeBucket(bucket, maxPerpendicularGap, maxAxialGap, result);
        }

        return result;
    }

    /// <summary>
    /// Сливает цепочки хорд одного SourceId с малым поворотом (тесселяция дуги).
    /// Связность: tip↔tip ≤ maxTipGap и |dir×dir| ≤ maxTurnSin. Ось = longest; span = min/max param.
    /// </summary>
    public static IReadOnlyList<WallContourSourceSegment> MergeSameSourceArcChains(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxTipGap,
        double maxTurnSin,
        double tolerance)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count <= 1)
        {
            return segments;
        }

        var byId = new Dictionary<long, List<WallContourSourceSegment>>();
        foreach (WallContourSourceSegment segment in segments)
        {
            if (!byId.TryGetValue(segment.SourceId, out List<WallContourSourceSegment>? list))
            {
                list = [];
                byId[segment.SourceId] = list;
            }

            list.Add(segment);
        }

        var result = new List<WallContourSourceSegment>(segments.Count);

        foreach (KeyValuePair<long, List<WallContourSourceSegment>> pair in byId)
        {
            if (pair.Value.Count == 1)
            {
                result.Add(pair.Value[0]);
                continue;
            }

            foreach (List<WallContourSourceSegment> component in BuildArcComponents(pair.Value, maxTipGap, maxTurnSin))
            {
                result.Add(EmitArcComponent(component, tolerance));
            }
        }

        return result;
    }

    private static List<List<WallContourSourceSegment>> BuildArcComponents(
        IReadOnlyList<WallContourSourceSegment> sameId,
        double maxTipGap,
        double maxTurnSin)
    {
        int count = sameId.Count;
        var parent = new int[count];
        for (int i = 0; i < count; i++)
        {
            parent[i] = i;
        }

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        void Union(int a, int b)
        {
            int ra = Find(a);
            int rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        for (int i = 0; i < count; i++)
        {
            for (int j = i + 1; j < count; j++)
            {
                if (!AreArcLinked(sameId[i], sameId[j], maxTipGap, maxTurnSin))
                {
                    continue;
                }

                Union(i, j);
            }
        }

        var groups = new Dictionary<int, List<WallContourSourceSegment>>();
        for (int i = 0; i < count; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out List<WallContourSourceSegment>? list))
            {
                list = [];
                groups[root] = list;
            }

            list.Add(sameId[i]);
        }

        return [.. groups.Values];
    }

    private static bool AreArcLinked(
        WallContourSourceSegment left,
        WallContourSourceSegment right,
        double maxTipGap,
        double maxTurnSin)
    {
        TopologyPoint leftDirection = left.WallDirection.Normalize();
        TopologyPoint rightDirection = right.WallDirection.Normalize();
        if (leftDirection.Dot(rightDirection) <= 0)
        {
            return false;
        }

        if (Math.Abs(leftDirection.Cross(rightDirection)) > maxTurnSin)
        {
            return false;
        }

        TopologyPoint[] leftTips = [left.Start, left.End];
        TopologyPoint[] rightTips = [right.Start, right.End];

        for (int i = 0; i < 2; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                if ((leftTips[i] - rightTips[j]).Length <= maxTipGap)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static WallContourSourceSegment EmitArcComponent(
        IReadOnlyList<WallContourSourceSegment> component,
        double tolerance)
    {
        if (component.Count == 1)
        {
            return component[0];
        }

        WallContourSourceSegment longest = component[0];
        double maxLength = 0;
        for (int index = 0; index < component.Count; index++)
        {
            double length = (component[index].End - component[index].Start).Length;
            if (length > maxLength)
            {
                maxLength = length;
                longest = component[index];
            }
        }

        TopologyPoint canonical = CanonicalDirection(longest.WallDirection);
        TopologyPoint longestStart = longest.Start;
        TopologyPoint longestEnd = longest.End;
        if (longest.WallDirection.Dot(canonical) < 0)
        {
            (longestStart, longestEnd) = (longestEnd, longestStart);
        }

        double longestTStart = longestStart.Dot(canonical);
        TopologyPoint origin = longestStart - (canonical * longestTStart);

        double tMin = double.MaxValue;
        double tMax = double.MinValue;

        for (int index = 0; index < component.Count; index++)
        {
            WallContourSourceSegment segment = component[index];
            TopologyPoint start = segment.Start;
            TopologyPoint end = segment.End;
            if (segment.WallDirection.Dot(canonical) < 0)
            {
                (start, end) = (end, start);
            }

            double t0 = start.Dot(canonical);
            double t1 = end.Dot(canonical);
            tMin = Math.Min(tMin, Math.Min(t0, t1));
            tMax = Math.Max(tMax, Math.Max(t0, t1));
        }

        if (tMax - tMin <= tolerance)
        {
            return longest;
        }

        TopologyPoint mergedStart = origin + (canonical * tMin);
        TopologyPoint mergedEnd = origin + (canonical * tMax);
        return new WallContourSourceSegment(longest.SourceId, mergedStart, mergedEnd, canonical);
    }

    private static void MergeBucket(
        IReadOnlyList<WallContourSourceSegment> bucket,
        double maxPerpendicularGap,
        double maxAxialGap,
        List<WallContourSourceSegment> result)
    {
        // Каноническое направление группы: у первого сегмента, повёрнутое так,
        // чтобы первая ненулевая компонента была неотрицательной. Так (0,1) и (0,-1)
        // приводятся к одному направлению.
        TopologyPoint canonical = CanonicalDirection(bucket[0].WallDirection);

        var oriented = new List<LayeredSegment>(bucket.Count);
        for (int index = 0; index < bucket.Count; index++)
        {
            WallContourSourceSegment segment = bucket[index];
            TopologyPoint start = segment.Start;
            TopologyPoint end = segment.End;

            // Если направление сегмента антипараллельно каноническому — меняем концы местами,
            // чтобы параметр вдоль оси рос от start к end.
            if (segment.WallDirection.Dot(canonical) < 0)
            {
                (start, end) = (end, start);
            }

            double tStart = start.Dot(canonical);
            double tEnd = end.Dot(canonical);

            if (tEnd < tStart)
            {
                (tStart, tEnd) = (tEnd, tStart);
            }

            // Перпендикулярный сдвиг: 2D cross-произведение даёт signed offset прямой от начала координат.
            double perpOffset = start.Cross(canonical);

            oriented.Add(new LayeredSegment(segment, start, tStart, tEnd, perpOffset));
        }

        // Группировка от опорной стены (не транзитом): стена входит в слой, только если Δperp
        // к опорной ≤ порога. Это не даёт «лесенке» из транзитно близких параллельных стен слипаться.
        var taken = new bool[oriented.Count];
        oriented.Sort(CompareByTStart);

        for (int anchorIndex = 0; anchorIndex < oriented.Count; anchorIndex++)
        {
            if (taken[anchorIndex])
            {
                continue;
            }

            LayeredSegment anchor = oriented[anchorIndex];
            var layer = new List<LayeredSegment> { anchor };
            taken[anchorIndex] = true;
            double layerTMin = anchor.TStart;
            double layerTMax = anchor.TMax;

            // Расширяем слой: Δperp к опоре ≤ порога и зазор проекций ≤ maxAxialGap.
            bool added;
            do
            {
                added = false;

                for (int index = 0; index < oriented.Count; index++)
                {
                    if (taken[index])
                    {
                        continue;
                    }

                    LayeredSegment candidate = oriented[index];

                    // Δperp к опоре ≤ порога; along-связность (перекрытие или зазор ≤ maxAxialGap) —
                    // общие предикаты в SegmentMergePredicate, та же геометрия, что в ParallelLineMerger.
                    if (!SegmentMergePredicate.WithinPerpGap(candidate.PerpOffset, anchor.PerpOffset, maxPerpendicularGap))
                    {
                        continue;
                    }

                    if (SegmentMergePredicate.AlongConnected(layerTMin, layerTMax, candidate.TStart, candidate.TMax, maxAxialGap))
                    {
                        layer.Add(candidate);
                        taken[index] = true;
                        layerTMin = Math.Min(layerTMin, candidate.TStart);
                        layerTMax = Math.Max(layerTMax, candidate.TMax);
                        added = true;
                    }
                }
            }
            while (added);

            EmitLayer(layer, canonical, result);
        }
    }

    private static void EmitLayer(
        IReadOnlyList<LayeredSegment> layer,
        TopologyPoint canonical,
        List<WallContourSourceSegment> result)
    {
        if (layer.Count == 1)
        {
            result.Add(layer[0].Source);
            return;
        }

        double tMin = double.MaxValue;
        double tMax = double.MinValue;
        LayeredSegment longest = layer[0];
        double maxLength = 0;

        for (int index = 0; index < layer.Count; index++)
        {
            LayeredSegment current = layer[index];
            tMin = Math.Min(tMin, current.TStart);
            tMax = Math.Max(tMax, current.TMax);

            double length = current.TMax - current.TStart;
            if (length > maxLength)
            {
                maxLength = length;
                longest = current;
            }
        }

        // Origin от ориентированного Start (после разворота к canonical), не от Source.Start:
        // иначе при антипараллельном WallDirection торец «отзеркаливается» вдоль оси.
        TopologyPoint origin = longest.Start - (canonical * longest.TStart);
        TopologyPoint mergedStart = origin + (canonical * tMin);
        TopologyPoint mergedEnd = origin + (canonical * tMax);

        result.Add(new WallContourSourceSegment(longest.Source.SourceId, mergedStart, mergedEnd, canonical));
    }

    private static int CompareByTStart(LayeredSegment left, LayeredSegment right) =>
        left.TStart < right.TStart ? -1 : left.TStart > right.TStart ? 1 : 0;

    // Ключ направления: округлённые компоненты канонического направления. Канонизация приводит
    // (0,1) и (0,-1) к одному ключу; округление ×1000 подавляет шум нормализации (0.9998 и т.п.).
    private static long GetDirectionKey(TopologyPoint direction)
    {
        TopologyPoint canonical = CanonicalDirection(direction);
        long dx = (long)Math.Round(canonical.X * 1000, MidpointRounding.AwayFromZero);
        long dy = (long)Math.Round(canonical.Y * 1000, MidpointRounding.AwayFromZero);
        return (dy << 32) ^ (uint)dx;
    }

    private static TopologyPoint CanonicalDirection(TopologyPoint direction)
    {
        // Нормализуем и поворачиваем так, чтобы первая ненулевая компонента была ≥ 0.
        TopologyPoint normalized = direction.Normalize();

        if (Math.Abs(normalized.X) > 1e-9)
        {
            return normalized.X < 0 ? normalized.Negate() : normalized;
        }

        return normalized.Y < 0 ? normalized.Negate() : normalized;
    }

    private sealed record LayeredSegment(
        WallContourSourceSegment Source,
        TopologyPoint Start,
        double TStart,
        double TMax,
        double PerpOffset);
}
