namespace GeometryUtils;

/// <summary>
/// Сливает коллинеарные осевые участки: один слой по направлению,
/// внутри слоя — Δperp к опоре и зазор/перекрытие проекций вдоль оси.
/// </summary>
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

    private static void MergeBucket(
        IReadOnlyList<WallContourSourceSegment> bucket,
        double maxPerpendicularGap,
        double maxAxialGap,
        List<WallContourSourceSegment> result)
    {
        // Каноническое направление группы: у самого длинного сегмента бакета (не у первого по
        // порядку входа — короткий обрезок, случайно попавший в бакет первым, не должен задавать
        // ось всей группы), повёрнутое так, чтобы первая ненулевая компонента была неотрицательной.
        // Так (0,1) и (0,-1) приводятся к одному направлению.
        WallContourSourceSegment longestInBucket = bucket[0];
        double maxBucketLength = longestInBucket.Start.DistanceTo(longestInBucket.End);

        for (int index = 1; index < bucket.Count; index++)
        {
            double length = bucket[index].Start.DistanceTo(bucket[index].End);
            if (length > maxBucketLength)
            {
                maxBucketLength = length;
                longestInBucket = bucket[index];
            }
        }

        TopologyPoint canonical = CanonicalDirection(longestInBucket.WallDirection);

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

            oriented.Add(new LayeredSegment(segment, tStart, tEnd, perpOffset));
        }

        // Группировка от опорной стены (не транзитом): стена входит в слой, только если Δperp
        // к опорной ≤ порога. Это не даёт «лесенке» из транзитно близких параллельных стен слипаться.
        bool[] taken = new bool[oriented.Count];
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
        var projected = new List<(double PerpOffset, double Length)>(layer.Count);

        for (int index = 0; index < layer.Count; index++)
        {
            LayeredSegment current = layer[index];
            tMin = Math.Min(tMin, current.TStart);
            tMax = Math.Max(tMax, current.TMax);

            double length = current.TMax - current.TStart;
            projected.Add((current.PerpOffset, length));

            if (length > maxLength)
            {
                maxLength = length;
                longest = current;
            }
        }

        // Perp-offset слоя — среднее по длине (SegmentMergePredicate.WeightedPerpOffset), не только
        // у самого длинного члена: та же логика, что в ParallelLineMerger.BuildMergedGroup — короткий
        // выброс на границе допуска не должен утаскивать итоговую линию к себе сильнее, чем стоит
        // его материал. longest используется только для SourceId (идентификация результата).
        double mergedPerpOffset = SegmentMergePredicate.WeightedPerpOffset(projected);

        // Perpendicular к canonical (rot90): т.к. perpOffset = start.Cross(canonical), точка
        // восстанавливается как canonical·t − perpendicular·perpOffset (обратное преобразование).
        var perpendicular = new TopologyPoint(-canonical.Y, canonical.X);
        TopologyPoint origin = perpendicular * -mergedPerpOffset;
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

        return Math.Abs(normalized.X) > 1e-9
            ? normalized.X < 0 ? normalized.Negate() : normalized
            : normalized.Y < 0 ? normalized.Negate() : normalized;
    }

    private sealed record LayeredSegment(
        WallContourSourceSegment Source,
        double TStart,
        double TMax,
        double PerpOffset);
}
