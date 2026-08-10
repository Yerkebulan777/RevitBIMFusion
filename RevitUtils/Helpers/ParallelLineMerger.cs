using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

/// <summary>
/// Объединение коллинеарных и почти параллельных (смещённых) линий в плоскости XY.
/// <para><b>Предусловие:</b> у каждого сегмента пара (Direction, Perpendicular) — ортонормированная
/// (Perpendicular = ±rot90(Direction), оба единичные). Только тогда координаты
/// (AlongMin, AlongMax, PerpOffset) обратимы в точку XY, и сегменты можно сравнивать между собой.
/// <see cref="CreateSegment"/> это гарантирует; ручная сборка <see cref="MergeableLineSegment{T}"/>
/// обязана делать то же самое.</para>
/// </summary>
public static class ParallelLineMerger
{
    /// <summary>
    /// Строит сегмент в канонической системе: Direction — вдоль оси, Perpendicular — поперёк (знак из hint).
    /// </summary>
    public static MergeableLineSegment<T> CreateSegment<T>(Line segment, XYZ perpendicularHint, T payload)
    {
        if (segment is null)
        {
            throw new ArgumentNullException(nameof(segment));
        }

        if (perpendicularHint is null)
        {
            throw new ArgumentNullException(nameof(perpendicularHint));
        }

        if (payload is null)
        {
            throw new ArgumentNullException(nameof(payload));
        }

        XYZ start = segment.GetEndPoint(0);
        XYZ end = segment.GetEndPoint(1);
        XYZ delta = end - start;

        if (delta.IsZeroLength())
        {
            throw new ArgumentException("Segment length is zero.", nameof(segment));
        }

        XYZ direction = VectorHelper.CanonicalGridDirection(delta);
        var perpendicular = new XYZ(-direction.Y, direction.X, 0);

        if (perpendicularHint.DotProduct(perpendicular) < 0)
        {
            perpendicular = perpendicular.Negate();
        }

        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);
        XYZ mid = segment.Evaluate(0.5, true);
        double perpOffset = mid.DotProduct(perpendicular);

        return new MergeableLineSegment<T>(
            segment,
            direction,
            perpendicular,
            alongMin,
            alongMax,
            perpOffset,
            payload);
    }

    /// <summary>
    /// Объединяет параллельные отрезки: Δperp ≤ parallelOffsetThresholdMm, разрыв вдоль оси ≤ collinearGapThresholdMm.
    /// Объединённая линия — по середине между min и max перпендикулярным смещением группы.
    /// </summary>
    public static List<MergedLineGroup<T>> Merge<T>(
        IReadOnlyList<MergeableLineSegment<T>> segments,
        double parallelOffsetThresholdMm,
        double collinearGapThresholdMm,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra = null)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        if (segments.Count == 0)
        {
            return [];
        }

        if (parallelOffsetThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelOffsetThresholdMm));
        }

        if (collinearGapThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearGapThresholdMm));
        }

        double parallelOffsetThreshold = UnitManager.MmToFoot(parallelOffsetThresholdMm);
        double collinearGapThreshold = UnitManager.MmToFoot(collinearGapThresholdMm);

        int[] parent = new int[segments.Count];
        for (int idx = 0; idx < parent.Length; idx++)
        {
            parent[idx] = idx;
        }

        for (int left = 0; left < segments.Count; left++)
        {
            int rootLeft = Find(parent, left);
            MergeableLineSegment<T> leftSegment = segments[left];

            // left фиксирован на весь внутренний проход — его TopologyPoint считаем один раз,
            // а не заново на каждой из (n − left) пар (CanMerge раньше пересчитывал его дважды
            // за вызов: в AreParallel и в ProjectInto).
            TopologyPoint leftDirection = ToTopologyPoint(leftSegment.Direction);
            TopologyPoint leftPerpendicular = ToTopologyPoint(leftSegment.Perpendicular);

            for (int right = left + 1; right < segments.Count; right++)
            {
                // Пара уже в одной компоненте — предикат ничего не изменит, считать его незачем.
                if (Find(parent, right) == rootLeft)
                {
                    continue;
                }

                if (CanMerge(
                        leftSegment,
                        leftDirection,
                        leftPerpendicular,
                        segments[right],
                        parallelOffsetThreshold,
                        collinearGapThreshold,
                        canMergeExtra))
                {
                    Union(parent, left, right);
                    rootLeft = Find(parent, left);
                }
            }
        }

        var groups = new Dictionary<int, List<MergeableLineSegment<T>>>();

        for (int idx = 0; idx < segments.Count; idx++)
        {
            int root = Find(parent, idx);
            if (!groups.TryGetValue(root, out List<MergeableLineSegment<T>>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(segments[idx]);
        }

        var merged = new List<MergedLineGroup<T>>(groups.Count);

        foreach (List<MergeableLineSegment<T>> group in groups.Values)
        {
            merged.Add(BuildMergedGroup(group));
        }

        return merged;
    }

    /// <summary>
    /// Строит Line по каноническим координатам. Делегирует в <see cref="CanonicalLineBuilder"/>;
    /// сохранён как тонкая обёртка, чтобы не ломать существующие вызовы.
    /// </summary>
    public static Line BuildSegment(
        XYZ direction,
        XYZ perpendicular,
        double alongMin,
        double alongMax,
        double perpOffset,
        double elevation) =>
        CanonicalLineBuilder.Build(direction, perpendicular, alongMin, alongMax, perpOffset, elevation);

    /// <summary>sin 5° — допуск параллельности, тот же что в <see cref="VectorHelper.IsParallel"/>.</summary>
    private static readonly double ParallelTolerance = Math.Sin(5.0 * Math.PI / 180.0);

    private static bool CanMerge<T>(
        MergeableLineSegment<T> left,
        TopologyPoint leftDirection,
        TopologyPoint leftPerpendicular,
        MergeableLineSegment<T> right,
        double parallelOffsetThreshold,
        double collinearGapThreshold,
        Func<MergeableLineSegment<T>, MergeableLineSegment<T>, bool>? canMergeExtra)
    {
        // right — на внутреннем цикле, свой на каждую пару; leftDirection/leftPerpendicular уже
        // посчитаны один раз на весь проход по right (см. Merge). rightDirection считаем один раз
        // за вызов и переиспользуем в AreParallel и в ProjectInto — раньше пересчитывался дважды.
        TopologyPoint rightDirection = ToTopologyPoint(right.Direction);

        // Геометрические предикаты — общие с контурным merger'ом (GeometryUtils.SegmentMergePredicate).
        if (!SegmentMergePredicate.AreParallel(leftDirection, rightDirection, ParallelTolerance))
        {
            return false;
        }

        // Perpendicular ориентирован по hint (внутрь помещения / наружу фасада), поэтому у двух
        // противолежащих сторон он противонаправлен. Проверка сонаправленности обязана идти до
        // сравнения смещений: без неё стороны, почти симметричные относительно нуля координат,
        // склеиваются независимо от реального расстояния между ними (комната 807: стены в 2325 мм
        // друг от друга дали |Δ| ≈ 175 мм и потеряли одну линию грани).
        if (left.Perpendicular.DotProduct(right.Perpendicular) <= 0)
        {
            return false;
        }

        // right пересчитывается в базис left. Сравнивать сырые PerpOffset/Along нельзя: это не
        // расстояния, а координаты, отсчитанные каждая по СВОЕЙ оси. При расхождении осей на угол ε
        // разность содержит слагаемое |удаление от начала координат| × ε — на модели в 100 м от
        // origin и ε = 1° это 1.7 м фиктивного зазора при бюджете 300 мм, и merge не состоится.
        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            leftDirection, leftPerpendicular, rightDirection, ToTopologyPoint(right.Perpendicular),
            right.AlongMin, right.AlongMax, right.PerpOffset);

        return SegmentMergePredicate.WithinPerpGap(left.PerpOffset, perpOffset, parallelOffsetThreshold)
            && SegmentMergePredicate.AlongConnected(left.AlongMin, left.AlongMax, alongMin, alongMax, collinearGapThreshold)
            && (canMergeExtra?.Invoke(left, right) ?? true);
    }

    /// <summary>Координаты <paramref name="item"/> в базисе <paramref name="frame"/> —
    /// адаптер к <see cref="SegmentMergePredicate.ProjectInto"/> (там же обоснование и предусловие).
    /// Вызывается по одному разу на член группы (BuildMergedGroup) — хоть left/right в CanMerge
    /// хоть здесь, хоть один вызов не оправдывает раздельное хранение TopologyPoint по месту.</summary>
    private static (double AlongMin, double AlongMax, double PerpOffset) ProjectInto<T>(
        MergeableLineSegment<T> frame,
        MergeableLineSegment<T> item) =>
        ReferenceEquals(frame, item)
            ? (item.AlongMin, item.AlongMax, item.PerpOffset)
            : SegmentMergePredicate.ProjectInto(
                ToTopologyPoint(frame.Direction),
                ToTopologyPoint(frame.Perpendicular),
                ToTopologyPoint(item.Direction),
                ToTopologyPoint(item.Perpendicular),
                item.AlongMin,
                item.AlongMax,
                item.PerpOffset);

    /// <summary>XYZ → TopologyPoint: только XY-компоненты, Z отбрасывается (плоскость вида).</summary>
    private static TopologyPoint ToTopologyPoint(XYZ vector) => new(vector.X, vector.Y);

    private static MergedLineGroup<T> BuildMergedGroup<T>(List<MergeableLineSegment<T>> group)
    {
        // Базис группы — самый длинный член. Допуск параллельности 5°, поэтому обрезок в 200 мм,
        // повёрнутый на 4°, не должен задавать ось 12-метровой стены (раньше брался group[0] —
        // произвольный по порядку входа), а along-пределы не должны складываться из чисел,
        // посчитанных каждое по своей оси.
        MergeableLineSegment<T> frame = group[0];

        for (int idx = 1; idx < group.Count; idx++)
        {
            if (group[idx].AlongMax - group[idx].AlongMin > frame.AlongMax - frame.AlongMin)
            {
                frame = group[idx];
            }
        }

        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        double weightedPerp = 0;
        double totalWeight = 0;

        foreach (MergeableLineSegment<T> item in group)
        {
            (double itemMin, double itemMax, double itemPerp) = ProjectInto(frame, item);

            alongMin = Math.Min(alongMin, itemMin);
            alongMax = Math.Max(alongMax, itemMax);

            // Взвешивание по длине: середина между крайними смещениями игнорировала, сколько на
            // каждом из них материала, и один короткий выброс на границе допуска уводил всю
            // объединённую линию на половину порога от реальной стены.
            double weight = Math.Max(itemMax - itemMin, 1e-9);

            weightedPerp += itemPerp * weight;
            totalWeight += weight;
        }

        double mergedPerpOffset = weightedPerp / totalWeight;
        double elevation = frame.Segment.GetEndPoint(0).Z;
        Line mergedSegment = BuildSegment(frame.Direction, frame.Perpendicular, alongMin, alongMax, mergedPerpOffset, elevation);

        return new MergedLineGroup<T>(
            frame.Direction,
            frame.Perpendicular,
            mergedPerpOffset,
            alongMin,
            alongMax,
            mergedSegment,
            group.Select(item => item.Payload).ToList());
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
