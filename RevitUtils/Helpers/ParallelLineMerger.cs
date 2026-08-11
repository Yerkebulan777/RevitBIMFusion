using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Models;

namespace RevitUtils.Helpers;

/// <summary>Объединение коллинеарных и почти параллельных (смещённых) линий в плоскости XY. Предусловие:
/// у каждого сегмента пара (Direction, Perpendicular) ортонормированная (Perpendicular = ±rot90(Direction),
/// оба единичные) — только тогда координаты (AlongMin, AlongMax, PerpOffset) обратимы в точку XY и
/// сегменты сравнимы между собой; CreateSegment это гарантирует, ручная сборка MergedLine
/// обязана делать то же самое.</summary>
public static class ParallelLineMerger
{
    /// <summary>
    /// Строит сегмент в канонической системе: Direction — вдоль оси, Perpendicular — поперёк (знак из hint).
    /// </summary>
    public static MergedLine<T> CreateSegment<T>(Line segment, XYZ perpendicularHint, T payload)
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

        return new MergedLine<T>(direction, perpendicular, alongMin, alongMax, perpOffset, [payload]);
    }

    /// <summary>
    /// Объединяет параллельные отрезки: Δperp ≤ parallelOffsetThresholdMm, разрыв вдоль оси ≤ collinearGapThresholdMm.
    /// Объединённая группа — общие оси самого длинного члена, perp-offset, взвешенный по длине членов.
    /// Перегрузка сохраняет прежнее поведение: перекрытие и мост судятся одним порогом.
    /// </summary>
    public static List<MergedLine<T>> Merge<T>(
        IReadOnlyList<MergedLine<T>> segments,
        double parallelOffsetThresholdMm,
        double collinearGapThresholdMm) =>
        Merge(segments, parallelOffsetThresholdMm, parallelOffsetThresholdMm, collinearGapThresholdMm);

    /// <summary>
    /// Объединяет параллельные отрезки: разрыв вдоль оси ≤ collinearGapThresholdMm; поперечное смещение
    /// Δperp ≤ overlapParallelOffsetThresholdMm, если along-интервалы пересекаются (короткий сегмент
    /// внутри или частично перекрывает длинный), иначе ≤ parallelOffsetThresholdMm (мост через зазор).
    /// Объединённая группа — общие оси самого длинного члена, perp-offset, взвешенный по длине членов.
    /// </summary>
    public static List<MergedLine<T>> Merge<T>(
        IReadOnlyList<MergedLine<T>> segments,
        double parallelOffsetThresholdMm,
        double overlapParallelOffsetThresholdMm,
        double collinearGapThresholdMm)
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

        if (overlapParallelOffsetThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapParallelOffsetThresholdMm));
        }

        if (collinearGapThresholdMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(collinearGapThresholdMm));
        }

        double parallelOffsetThreshold = UnitManager.MmToFoot(parallelOffsetThresholdMm);
        double overlapParallelOffsetThreshold = UnitManager.MmToFoot(overlapParallelOffsetThresholdMm);
        double collinearGapThreshold = UnitManager.MmToFoot(collinearGapThresholdMm);

        int[] parent = new int[segments.Count];
        for (int idx = 0; idx < parent.Length; idx++)
        {
            parent[idx] = idx;
        }

        // Оси всех сегментов — в plain double один раз на сегмент. Внутренний цикл перебирает O(n²)
        // пар, а каждое обращение к XYZ.X/.Y и каждый XYZ.DotProduct — вызов через interop Revit API;
        // значения при этом те же самые (Perpendicular всегда лежит в XY, см. CreateSegment).
        var axes = new SegmentAxes[segments.Count];

        for (int idx = 0; idx < segments.Count; idx++)
        {
            axes[idx] = new SegmentAxes(ToTopologyPoint(segments[idx].Direction), ToTopologyPoint(segments[idx].Perpendicular));
        }

        for (int left = 0; left < segments.Count; left++)
        {
            int rootLeft = Find(parent, left);
            MergedLine<T> leftSegment = segments[left];
            SegmentAxes leftAxes = axes[left];

            for (int right = left + 1; right < segments.Count; right++)
            {
                // Пара уже в одной компоненте — предикат ничего не изменит, считать его незачем.
                if (Find(parent, right) == rootLeft)
                {
                    continue;
                }

                if (CanMerge(
                        leftSegment,
                        leftAxes,
                        segments[right],
                        axes[right],
                        parallelOffsetThreshold,
                        overlapParallelOffsetThreshold,
                        collinearGapThreshold))
                {
                    Union(parent, left, right);
                    rootLeft = Find(parent, left);
                }
            }
        }

        var groups = new Dictionary<int, List<MergedLine<T>>>();

        for (int idx = 0; idx < segments.Count; idx++)
        {
            int root = Find(parent, idx);
            if (!groups.TryGetValue(root, out List<MergedLine<T>>? group))
            {
                group = [];
                groups[root] = group;
            }

            group.Add(segments[idx]);
        }

        var merged = new List<MergedLine<T>>(groups.Count);

        foreach (List<MergedLine<T>> group in groups.Values)
        {
            merged.Add(BuildMergedLine(group));
        }

        return merged;
    }

    /// <summary>sin 3° — допуск параллельности, тот же что в VectorHelper.IsParallel.</summary>
    private static readonly double ParallelTolerance = Math.Sin(3.0 * Math.PI / 180.0);

    /// <summary>Ортонормированная пара осей сегмента в plain double — считается один раз на сегмент.</summary>
    private readonly record struct SegmentAxes(TopologyPoint Direction, TopologyPoint Perpendicular);

    private static bool CanMerge<T>(
        MergedLine<T> left,
        SegmentAxes leftAxes,
        MergedLine<T> right,
        SegmentAxes rightAxes,
        double parallelOffsetThreshold,
        double overlapParallelOffsetThreshold,
        double collinearGapThreshold)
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
    private static (double AlongMin, double AlongMax, double PerpOffset) ProjectInto<T>(
        MergedLine<T> frame,
        MergedLine<T> item) =>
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

    private static MergedLine<T> BuildMergedLine<T>(List<MergedLine<T>> group)
    {
        // Базис группы — самый длинный член. Допуск параллельности 3°, поэтому обрезок в 200 мм,
        // повёрнутый на 2°, не должен задавать ось 12-метровой стены (раньше брался group[0] —
        // произвольный по порядку входа), а along-пределы не должны складываться из чисел,
        // посчитанных каждое по своей оси.
        MergedLine<T> frame = group[0];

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

        foreach (MergedLine<T> item in group)
        {
            (double itemMin, double itemMax, double itemPerp) = ProjectInto(frame, item);

            alongMin = Math.Min(alongMin, itemMin);
            alongMax = Math.Max(alongMax, itemMax);
            projected.Add((itemPerp, itemMax - itemMin));
        }

        // Взвешивание по длине (SegmentMergePredicate.WeightedPerpOffset): середина между крайними
        // смещениями игнорировала, сколько на каждом из них материала, и один короткий выброс на
        // границе допуска уводил всю объединённую линию на половину порога от реальной стены.
        double mergedPerpOffset = SegmentMergePredicate.WeightedPerpOffset(projected);

        return new MergedLine<T>(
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
