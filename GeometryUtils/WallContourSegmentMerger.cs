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
    /// Объединить коллинеарные сегменты с перекрытием/касанием проекций вдоль оси.
    /// </summary>
    /// <param name="segments">Исходные участки (любой порядок).</param>
    /// <param name="touchGap">Максимальный зазор вдоль оси между концом одной цепочки и началом следующей, при котором они сливаются (в тех же единицах, что и координаты).</param>
    /// <param name="tolerance">Допуск геометрии (нулевая длина, нормализация направления).</param>
    /// <remarks>
    /// Инварианты:
    /// - один сегмент на входе → он же на выходе;
    /// - две коллинеарные с перекрытием проекций → одна, длина = объединение интервалов;
    /// - две коллинеарные с зазором &gt; touchGap → две;
    /// - две коллинеарные с зазором ≤ touchGap → одна;
    /// - две непараллельные → две (разные группы по направлению).
    /// </remarks>
    public static IReadOnlyList<WallContourSourceSegment> MergeCollinearOverlapping(
        IReadOnlyList<WallContourSourceSegment> segments,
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
            MergeBucket(bucket, touchGap, tolerance, result);
        }

        return result;
    }

    private static void MergeBucket(
        IReadOnlyList<WallContourSourceSegment> bucket,
        double touchGap,
        double tolerance,
        List<WallContourSourceSegment> result)
    {
        // Каноническое направление группы: у первого сегмента, повёрнутое так,
        // чтобы первая ненулевая компонента была неотрицательной. Так (0,1) и (0,-1)
        // приводятся к одному направлению.
        TopologyPoint canonical = CanonicalDirection(bucket[0].WallDirection);

        // Ориентируем каждый сегмент по canonical и считаем параметр вдоль оси.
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

            oriented.Add(new OrientedSegment(segment, start, end, tStart, tEnd));
        }

        oriented.Sort(CompareByTStart);

        // Слияние перекрывающихся/касающихся интервалов в цепочки.
        int chainStart = 0;
        double chainTMax = oriented[0].TMax;

        for (int index = 1; index < oriented.Count; index++)
        {
            if (oriented[index].TStart > chainTMax + touchGap)
            {
                EmitChain(oriented, chainStart, index, canonical, result);
                chainStart = index;
            }

            if (oriented[index].TMax > chainTMax)
            {
                chainTMax = oriented[index].TMax;
            }
        }

        EmitChain(oriented, chainStart, oriented.Count, canonical, result);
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
        double TMax);
}
