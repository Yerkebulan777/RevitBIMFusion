namespace GeometryUtils;

/// <summary>
/// Сливает коллинеарные стеновые участки с перекрывающимися (или почти касающимися) проекциями
/// на ось стены в один сегмент. Устраняет многослойные/перекрывающиеся фасадные сегменты
/// (несущий слой + облицовка, пилон + простенок), которые иначе вызывают самопересечение
/// в <see cref="WallContourBuilder.Build"/>.
/// </summary>
public static class WallContourSegmentMerger
{
    /// <summary>
    /// Объединить коллинеарные сегменты одного слоя с перекрытием/касанием проекций вдоль оси.
    /// </summary>
    /// <param name="segments">Исходные участки (любой порядок).</param>
    /// <param name="maxPerpendicularGap">Максимальный перпендикулярный сдвиг между параллельными осями стен, при котором они считаются одним слоем (в тех же единицах, что и координаты).</param>
    /// <param name="touchGap">Максимальный зазор вдоль оси между концом одной цепочки и началом следующей, при котором они сливаются (в тех же единицах, что и координаты).</param>
    /// <param name="tolerance">Допуск геометрии (нулевая длина, нормализация направления).</param>
    /// <remarks>
    /// Критерий слияния — тройной: одинаковая ориентация оси, перпендикулярный сдвиг ≤ maxPerpendicularGap
    /// (один слой фасадного пирога), перекрытие или касание проекций на ось стены в пределах touchGap.
    /// Соседние простенки одного фасада на разных перпендикулярных линиях (Δ &gt; maxPerpendicularGap)
    /// остаются раздельными — это разные стороны контура.
    /// </remarks>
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
            long key = GetDirectionKey(segment.WallDirection, tolerance);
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

        // Ориентируем каждый сегмент по canonical, считаем параметр вдоль оси и перпендикулярный сдвиг.
        var oriented = new List<OrientedSegment>(bucket.Count);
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

            // Перпендикулярный сдвиг: расстояние от точки до прямой y = canonical*x через начало координат.
            // 2D cross-произжение даёт signed offset; берём у каждой точки — они равны для коллинеарной стены.
            double perpOffset = start.Cross(canonical);

            oriented.Add(new OrientedSegment(segment, start, end, tStart, tEnd, perpOffset));
        }

        // Кластеризация по перпендикулярному сдвигу: сначала сортируем по |perpOffset|,
        // потом собираем группы, где соседние отличаются ≤ maxPerpendicularGap.
        oriented.Sort(CompareByPerpOffset);

        int clusterStart = 0;

        for (int index = 1; index <= oriented.Count; index++)
        {
            bool endOfCluster = index == oriented.Count
                || Math.Abs(oriented[index].PerpOffset - oriented[index - 1].PerpOffset) > maxPerpendicularGap;

            if (endOfCluster)
            {
                MergeClusterByOverlap(oriented, clusterStart, index, canonical, touchGap, result);
                clusterStart = index;
            }
        }
    }

    private static void MergeClusterByOverlap(
        IReadOnlyList<OrientedSegment> oriented,
        int clusterStart,
        int clusterEndExclusive,
        TopologyPoint canonical,
        double touchGap,
        List<WallContourSourceSegment> result)
    {
        // Внутри кластера (один перпендикулярный слой) сортируем по параметру вдоль оси
        // и сливаем перекрывающиеся/касающиеся интервалы в цепочки.
        var slice = new List<OrientedSegment>(clusterEndExclusive - clusterStart);
        for (int index = clusterStart; index < clusterEndExclusive; index++)
        {
            slice.Add(oriented[index]);
        }

        slice.Sort(CompareByTStart);

        int chainStart = 0;
        double chainTMax = slice[0].TMax;

        for (int index = 1; index < slice.Count; index++)
        {
            if (slice[index].TStart > chainTMax + touchGap)
            {
                EmitChain(slice, chainStart, index, canonical, result);
                chainStart = index;
            }

            if (slice[index].TMax > chainTMax)
            {
                chainTMax = slice[index].TMax;
            }
        }

        EmitChain(slice, chainStart, slice.Count, canonical, result);
    }

    private static void EmitChain(
        IReadOnlyList<OrientedSegment> oriented,
        int start,
        int endExclusive,
        TopologyPoint canonical,
        List<WallContourSourceSegment> result)
    {
        if (endExclusive == start + 1)
        {
            // Без перекрытия — отдаём исходный сегмент как есть.
            result.Add(oriented[start].Source);
            return;
        }

        double tMin = double.MaxValue;
        double tMax = double.MinValue;
        OrientedSegment longest = oriented[start];
        double maxLength = 0;

        for (int index = start; index < endExclusive; index++)
        {
            OrientedSegment current = oriented[index];

            if (current.TStart < tMin)
            {
                tMin = current.TStart;
            }

            if (current.TMax > tMax)
            {
                tMax = current.TMax;
            }

            double length = current.TMax - current.TStart;
            if (length > maxLength)
            {
                maxLength = length;
                longest = current;
            }
        }

        // Перпендикулярная компонента (сдвиг прямой от начала координат) берётся у самого
        // длинного участника — он наиболее представителен. origin = longest.Start - dir*tStart_longest.
        TopologyPoint origin = longest.Start - (canonical * longest.TStart);
        TopologyPoint mergedStart = origin + (canonical * tMin);
        TopologyPoint mergedEnd = origin + (canonical * tMax);

        result.Add(new WallContourSourceSegment(longest.Source.SourceId, mergedStart, mergedEnd, longest.Source.WallDirection));
    }

    private static int CompareByTStart(OrientedSegment left, OrientedSegment right) =>
        left.TStart < right.TStart ? -1 : left.TStart > right.TStart ? 1 : 0;

    private static int CompareByPerpOffset(OrientedSegment left, OrientedSegment right)
    {
        double dl = Math.Abs(left.PerpOffset);
        double dr = Math.Abs(right.PerpOffset);
        return dl < dr ? -1 : dl > dr ? 1 : 0;
    }

    /// <summary>
    /// Ключ группы направления: округлённые компоненты канонического направления.
    /// Канонизация приводит (0,1) и (0,-1) к одному ключу.
    /// </summary>
    private static long GetDirectionKey(TopologyPoint direction, double tolerance)
    {
        TopologyPoint canonical = CanonicalDirection(direction);
        // Округление до 3 знаков подавляет шум нормализации (0.9998 и т.п.).
        // Масштабирование ×1000 и упаковка (dx,dy) в long: dx в младших 32 битах, dy в старших.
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

    private sealed record OrientedSegment(
        WallContourSourceSegment Source,
        TopologyPoint Start,
        TopologyPoint End,
        double TStart,
        double TMax,
        double PerpOffset);
}
