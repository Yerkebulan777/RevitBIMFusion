namespace GeometryUtils;

/// <summary>Объединение коллинеарных и почти параллельных отрезков в плоскости XY; оси сегментов ортонормированы (CreateSegment).</summary>
public static class ParallelLineMerger
{
    /// <summary>Строит сегмент в канонической системе Direction × Perpendicular (знак Perpendicular из hint).</summary>
    public static TLine CreateSegment<TLine, TPayload>(
        TopologyPoint start,
        TopologyPoint end,
        TopologyPoint perpendicularHint,
        TPayload payload,
        Func<TopologyPoint, TopologyPoint, double, double, double, IReadOnlyList<TPayload>, TLine> create)
        where TLine : IParallelLineSegment<TPayload>
    {
        if (payload is null)
        {
            throw new ArgumentNullException(nameof(payload));
        }

        if (create is null)
        {
            throw new ArgumentNullException(nameof(create));
        }

        TopologyPoint delta = end - start;

        if (delta.IsZeroLength())
        {
            throw new ArgumentException("Segment length is zero.", nameof(end));
        }

        TopologyPoint direction = CanonicalGridDirection(delta);
        var perpendicular = new TopologyPoint(-direction.Y, direction.X);

        if (perpendicularHint.Dot(perpendicular) < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.Dot(direction);
        double alongEnd = end.Dot(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);
        TopologyPoint mid = (start + end) / 2;
        double perpOffset = mid.Dot(perpendicular);

        return create(direction, perpendicular, alongMin, alongMax, perpOffset, [payload]);
    }

    /// <summary>Union-find merge параллельных отрезков; пороги parallelOffset, overlapParallelOffset, collinearGap в единицах координат.</summary>
    public static List<TLine> Merge<TLine, TPayload>(
        IReadOnlyList<TLine> segments,
        double parallelOffset,
        double overlapParallelOffset,
        double collinearGap,
        Func<TopologyPoint, TopologyPoint, double, double, double, IReadOnlyList<TPayload>, TLine> create)
        where TLine : IParallelLineSegment<TPayload>
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (create is null)
        {
            throw new ArgumentNullException(nameof(create));
        }

        if (segments.Count == 0)
        {
            return [];
        }

        if (parallelOffset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelOffset));
        }

        if (overlapParallelOffset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapParallelOffset));
        }

        if (collinearGap < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearGap));
        }

        int[] parent = new int[segments.Count];
        for (int idx = 0; idx < parent.Length; idx++)
        {
            parent[idx] = idx;
        }

        var axes = new SegmentAxes[segments.Count];

        for (int idx = 0; idx < segments.Count; idx++)
        {
            axes[idx] = new SegmentAxes(segments[idx].Direction, segments[idx].Perpendicular);
        }

        for (int left = 0; left < segments.Count; left++)
        {
            int rootLeft = Find(parent, left);
            TLine leftSegment = segments[left];
            SegmentAxes leftAxes = axes[left];

            for (int right = left + 1; right < segments.Count; right++)
            {
                // Пара уже в одной компоненте — предикат ничего не изменит, считать его незачем.
                if (Find(parent, right) == rootLeft)
                {
                    continue;
                }

                if (CanMerge<TLine, TPayload>(
                        leftSegment,
                        leftAxes,
                        segments[right],
                        axes[right],
                        parallelOffset,
                        overlapParallelOffset,
                        collinearGap))
                {
                    Union(parent, left, right);
                    rootLeft = Find(parent, left);
                }
            }
        }

        var groups = new Dictionary<int, List<TLine>>();

        for (int idx = 0; idx < segments.Count; idx++)
        {
            int root = Find(parent, idx);
            if (!groups.TryGetValue(root, out List<TLine>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(segments[idx]);
        }

        var merged = new List<TLine>(groups.Count);

        foreach (List<TLine> group in groups.Values)
        {
            merged.Add(BuildMergedLine(group, create));
        }

        return merged;
    }

    // sin 3° — допуск параллельности, тот же что в VectorHelper.IsParallel
    private static readonly double ParallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);

    private readonly record struct SegmentAxes(TopologyPoint Direction, TopologyPoint Perpendicular);

    private static TopologyPoint CanonicalGridDirection(TopologyPoint dir)
    {
        TopologyPoint xy = dir.Normalize();
        if (xy.X < -1e-9 || (Math.Abs(xy.X) < 1e-9 && xy.Y < 0))
        {
            xy = xy.Negate();
        }

        return xy;
    }

    private static bool CanMerge<TLine, TPayload>(
        TLine left,
        SegmentAxes leftAxes,
        TLine right,
        SegmentAxes rightAxes,
        double parallelOffsetThreshold,
        double overlapParallelOffsetThreshold,
        double collinearGapThreshold)
        where TLine : IParallelLineSegment<TPayload>
    {
        // Геометрические предикаты — общие с контурным merger'ом (GeometryUtils.SegmentMergePredicate).
        if (!SegmentMergePredicate.AreParallel(leftAxes.Direction, rightAxes.Direction, ParallelTolerance))
        {
            return false;
        }

        // Perpendicular ориентирован по hint (внутрь помещения / наружу фасада), поэтому у двух
        // противолежащих сторон он противонаправлен. Проверка сонаправленности обязана идти до
        // сравнения смещений: без неё стороны, почти симметричные относительно нуля координат,
        // склеиваются независимо от реального расстояния между ними (комната 807: стены в 2325 мм
        // друг от друга дали |Δ| ≈ 175 мм и потеряли одну линию грани).
        if (leftAxes.Perpendicular.Dot(rightAxes.Perpendicular) <= 0)
        {
            return false;
        }

        // right пересчитывается в базис left. Сравнивать сырые PerpOffset/Along нельзя: это не
        // расстояния, а координаты, отсчитанные каждая по СВОЕЙ оси. При расхождении осей на угол ε
        // разность содержит слагаемое |удаление от начала координат| × ε — на модели в 100 м от
        // origin и ε = 1° это 1.7 м фиктивного зазора при бюджете 300 мм, и merge не состоится.
        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            leftAxes.Direction, leftAxes.Perpendicular, rightAxes.Direction, rightAxes.Perpendicular,
            right.AlongMin, right.AlongMax, right.PerpOffset);

        // Пересечение along-интервалов (короткая грань внутри или частично перекрывает длинную) допускает
        // больший поперечный сдвиг — ослабленный порог; мост через зазор судится строже (стандартный).
        bool overlapping = left.AlongMin <= alongMax && alongMin <= left.AlongMax;
        double perpThreshold = overlapping ? overlapParallelOffsetThreshold : parallelOffsetThreshold;

        return SegmentMergePredicate.WithinPerpGap(left.PerpOffset, perpOffset, perpThreshold)
            && SegmentMergePredicate.AlongConnected(left.AlongMin, left.AlongMax, alongMin, alongMax, collinearGapThreshold);
    }

    // Координаты item в базисе frame — адаптер к SegmentMergePredicate.ProjectInto (там же обоснование
    // и предусловие). Вызывается по одному разу на член группы (BuildMergedLine) — один вызов не
    // оправдывает отдельный хоистинг TopologyPoint, как для left/right в CanMerge.
    private static (double AlongMin, double AlongMax, double PerpOffset) ProjectInto<TLine, TPayload>(
        TLine frame,
        TLine item)
        where TLine : IParallelLineSegment<TPayload> =>
        ReferenceEquals(frame, item)
            ? (item.AlongMin, item.AlongMax, item.PerpOffset)
            : SegmentMergePredicate.ProjectInto(
                frame.Direction,
                frame.Perpendicular,
                item.Direction,
                item.Perpendicular,
                item.AlongMin,
                item.AlongMax,
                item.PerpOffset);

    private static TLine BuildMergedLine<TLine, TPayload>(
        List<TLine> group,
        Func<TopologyPoint, TopologyPoint, double, double, double, IReadOnlyList<TPayload>, TLine> create)
        where TLine : IParallelLineSegment<TPayload>
    {
        // Базис группы — самый длинный член. Допуск параллельности 3°, поэтому обрезок в 200 мм,
        // повёрнутый на 2°, не должен задавать ось 12-метровой стены (раньше брался group[0] —
        // произвольный по порядку входа), а along-пределы не должны складываться из чисел,
        // посчитанных каждое по своей оси.
        TLine frame = group[0];

        for (int idx = 1; idx < group.Count; idx++)
        {
            if (group[idx].AlongMax - group[idx].AlongMin > frame.AlongMax - frame.AlongMin)
            {
                frame = group[idx];
            }
        }

        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        var projected = new List<(double PerpOffset, double Length)>(group.Count);

        foreach (TLine item in group)
        {
            (double itemMin, double itemMax, double itemPerp) = ProjectInto<TLine, TPayload>(frame, item);

            alongMin = Math.Min(alongMin, itemMin);
            alongMax = Math.Max(alongMax, itemMax);
            projected.Add((itemPerp, itemMax - itemMin));
        }

        // Взвешивание по длине (SegmentMergePredicate.WeightedPerpOffset): середина между крайними
        // смещениями игнорировала, сколько на каждом из них материала, и один короткий выброс на
        // границе допуска уводил всю объединённую линию на половину порога от реальной стены.
        double mergedPerpOffset = SegmentMergePredicate.WeightedPerpOffset(projected);

        return create(
            frame.Direction,
            frame.Perpendicular,
            alongMin,
            alongMax,
            mergedPerpOffset,
            group.SelectMany(static item => item.Payloads).ToList());
    }

    private static int Find(int[] parent, int index)
    {
        while (parent[index] != index)
        {
            parent[index] = parent[parent[index]];
            index = parent[index];
        }

        return index;
    }

    private static void Union(int[] parent, int left, int right)
    {
        int rootLeft = Find(parent, left);
        int rootRight = Find(parent, right);

        if (rootLeft != rootRight)
        {
            parent[rootRight] = rootLeft;
        }
    }
}
