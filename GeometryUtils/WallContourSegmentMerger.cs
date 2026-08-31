using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>
/// Сливает коллинеарные осевые участки: один слой по направлению,
/// внутри слоя — Δperp к опоре и зазор/перекрытие проекций вдоль оси.
/// </summary>
public static class WallContourSegmentMerger
{
    /// maxPerpendicularGap — max |Δperp| от опорного сегмента слоя; maxAxialGap — max зазор проекций
    /// вдоль оси (мост через колонну); minGuideWidth — направление и SourceId слоя у стены ≥ порога.
    public static IReadOnlyList<WallContourSourceSegment> MergeCollinearOverlapping(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxPerpendicularGap,
        double maxAxialGap,
        double tolerance,
        double minGuideWidth)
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
            MergeBucket(bucket, maxPerpendicularGap, maxAxialGap, minGuideWidth, result);
        }

        return result;
    }

    private static void MergeBucket(
        IReadOnlyList<WallContourSourceSegment> bucket,
        double maxPerpendicularGap,
        double maxAxialGap,
        double minGuideWidth,
        List<WallContourSourceSegment> result)
    {
        // Направление группы: стена ≥ minGuideWidth (толще обшивки); иначе самый длинный.
        WallContourSourceSegment guide = PickGuide(bucket, minGuideWidth);
        XYZ canonical = CanonicalDirection(guide.WallDirection);

        var oriented = new List<LayeredSegment>(bucket.Count);
        for (int index = 0; index < bucket.Count; index++)
        {
            WallContourSourceSegment segment = bucket[index];
            XYZ start = segment.Start;
            XYZ end = segment.End;

            // Если направление сегмента антипараллельно каноническому — меняем концы местами,
            // чтобы параметр вдоль оси рос от start к end.
            if (segment.WallDirection.DotProduct(canonical) < 0)
            {
                (start, end) = (end, start);
            }

            double tStart = start.DotProduct(canonical);
            double tEnd = end.DotProduct(canonical);

            if (tEnd < tStart)
            {
                (tStart, tEnd) = (tEnd, tStart);
            }

            // Перпендикулярный сдвиг: 2D cross-произведение даёт signed offset прямой от начала координат.
            double perpOffset = PlanarMath.CrossZ(start, canonical);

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
                    // Общие предикаты в SegmentMergePredicate для контурного и room merge.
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

            EmitLayer(layer, canonical, minGuideWidth, result);
        }
    }

    private static void EmitLayer(
        IReadOnlyList<LayeredSegment> layer,
        XYZ canonical,
        double minGuideWidth,
        List<WallContourSourceSegment> result)
    {
        if (layer.Count == 1)
        {
            result.Add(layer[0].Source);
            return;
        }

        double tMin = double.MaxValue;
        double tMax = double.MinValue;
        var sources = new List<WallContourSourceSegment>(layer.Count);
        var projected = new List<(double PerpOffset, double Length)>(layer.Count);

        for (int index = 0; index < layer.Count; index++)
        {
            LayeredSegment current = layer[index];
            tMin = Math.Min(tMin, current.TStart);
            tMax = Math.Max(tMax, current.TMax);
            sources.Add(current.Source);
            projected.Add((current.PerpOffset, current.TMax - current.TStart));
        }

        WallContourSourceSegment guide = PickGuide(sources, minGuideWidth);
        double mergedPerpOffset = SegmentMergePredicate.WeightedPerpOffset(projected);

        var perpendicular = new XYZ(-canonical.Y, canonical.X, 0);
        XYZ origin = perpendicular * -mergedPerpOffset;
        XYZ mergedStart = origin + (canonical * tMin);
        XYZ mergedEnd = origin + (canonical * tMax);

        result.Add(new WallContourSourceSegment(
            guide.SourceId,
            mergedStart,
            mergedEnd,
            canonical,
            guide.Width));
    }

    private static WallContourSourceSegment PickGuide(
        IReadOnlyList<WallContourSourceSegment> segments,
        double minGuideWidth)
    {
        WallContourSourceSegment longest = segments[0];
        double maxLength = longest.Start.DistanceTo(longest.End);
        WallContourSourceSegment? thickest = null;
        double maxWidth = minGuideWidth;
        double maxThickLength = -1;

        foreach (WallContourSourceSegment segment in segments)
        {
            double length = segment.Start.DistanceTo(segment.End);
            if (length > maxLength)
            {
                maxLength = length;
                longest = segment;
            }

            if (segment.Width < minGuideWidth)
            {
                continue;
            }

            if (thickest is null || segment.Width > maxWidth || (segment.Width == maxWidth && length > maxThickLength))
            {
                thickest = segment;
                maxWidth = segment.Width;
                maxThickLength = length;
            }
        }

        return thickest ?? longest;
    }

    private static int CompareByTStart(LayeredSegment left, LayeredSegment right) =>
        left.TStart < right.TStart ? -1 : left.TStart > right.TStart ? 1 : 0;

    // Ключ направления: округлённые компоненты канонического направления. Канонизация приводит
    // (0,1) и (0,-1) к одному ключу; округление ×1000 подавляет шум нормализации (0.9998 и т.п.).
    private static long GetDirectionKey(XYZ direction)
    {
        XYZ canonical = CanonicalDirection(direction);
        long dx = (long)Math.Round(canonical.X * 1000, MidpointRounding.AwayFromZero);
        long dy = (long)Math.Round(canonical.Y * 1000, MidpointRounding.AwayFromZero);
        return (dy << 32) ^ (uint)dx;
    }

    private static XYZ CanonicalDirection(XYZ direction)
    {
        // Нормализуем и поворачиваем так, чтобы первая ненулевая компонента была ≥ 0.
        if (direction.IsZeroLength())
        {
            return XYZ.Zero;
        }

        XYZ normalized = direction.Normalize();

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
