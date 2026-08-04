namespace GeometryUtils;

/// <summary>Сливает коллинеарные параллельные слои стеновых участков с перекрытием/касанием проекций на ось.</summary>
public static class WallContourSegmentMerger
{
    /// <summary>Объединить коллинеарные сегменты одного слоя (Δperp ≤ maxPerpendicularGap от опорной и зазор проекций ≤ touchGap).</summary>
    public static IReadOnlyList<WallContourSourceSegment> MergeCollinearOverlapping(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxPerpendicularGap,
        double touchGap,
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
            MergeBucket(bucket, maxPerpendicularGap, touchGap, result);
        }

        return result;
    }

    private static void MergeBucket(
        IReadOnlyList<WallContourSourceSegment> bucket,
        double maxPerpendicularGap,
        double touchGap,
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

            // Расширяем слой, пока есть добавления: кандидат берётся, если Δperp к опорной ≤ порога
            // и зазор его проекции до объединённой проекции слоя ≤ touchGap (перекрытие или касание).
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

                    if (Math.Abs(candidate.PerpOffset - anchor.PerpOffset) > maxPerpendicularGap)
                    {
                        continue;
                    }

                    double gapBetween = candidate.TStart > layerTMax
                        ? candidate.TStart - layerTMax
                        : candidate.TMax < layerTMin ? layerTMin - candidate.TMax : 0;

                    if (gapBetween <= touchGap)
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
