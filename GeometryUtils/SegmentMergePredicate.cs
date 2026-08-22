namespace GeometryUtils;

/// <summary>
/// Общие геометрические предикаты слияния коллинеарных / почти параллельных отрезков.
/// Единственное место трёх проверок, ранее дублированных в WallContourSegmentMerger
/// (GeometryUtils, контур периметра) и RoomLineMerger (AutoDimensionModule, merge линий помещений).
/// Каждая оболочка сохраняет свою стратегию группировки (якорная / транзитная) и тип вывода —
/// сюда вынесена только чистая геометрия.
/// </summary>
public static class SegmentMergePredicate
{
    /// <summary>
    /// Допуск <c>XYZ.IsAlmostEqualTo</c> (1e-9). Периметр передаёт свой sin(3°) явно.
    /// </summary>
    public const double AlmostEqualTolerance = 1e-9;

    /// <summary>
    /// Параллельность осей: |sin угла| &lt; parallelTolerance. Направления нормализованы.
    /// По умолчанию — AlmostEqualTolerance (как Revit). Контур периметра передаёт sin(3°).
    /// </summary>
    public static bool AreParallel(TopologyPoint directionA, TopologyPoint directionB, double parallelTolerance = AlmostEqualTolerance) =>
        Math.Abs(directionA.Cross(directionB)) < parallelTolerance;

    /// <summary>Перпендикулярность: |dot| &lt; AlmostEqualTolerance. Направления нормализованы.</summary>
    public static bool ArePerpendicular(TopologyPoint directionA, TopologyPoint directionB) =>
        Math.Abs(directionA.Dot(directionB)) < AlmostEqualTolerance;

    /// <summary>Сонаправленность (не встречные): Dot ≥ 1 − AlmostEqualTolerance. Направления нормализованы.</summary>
    public static bool AreCoDirectional(TopologyPoint directionA, TopologyPoint directionB) =>
        directionA.Dot(directionB) >= 1.0 - AlmostEqualTolerance;

    /// <summary>
    /// Поперечное смещение в пределах порога: |Δperp| ≤ perpThreshold.
    /// </summary>
    public static bool WithinPerpGap(double perpOffsetA, double perpOffsetB, double perpThreshold) =>
        Math.Abs(perpOffsetA - perpOffsetB) <= perpThreshold;

    /// <summary>Пересчёт координат отрезка из его собственного базиса в базис другого отрезка.
    /// AlongMin/AlongMax/PerpOffset — не расстояния, а координаты, отсчитанные каждая по своей оси:
    /// прямая разность двух таких чисел содержит слагаемое «удаление от начала координат × угол
    /// расхождения осей» (на плане в 100 м от origin и расхождении 1° это ≈1.7 м фиктивного зазора),
    /// поэтому перед применением порогов один отрезок пересчитывается в базис другого. Предусловие:
    /// обе пары (direction, perpendicular) ортонормированы — тогда точка восстанавливается точно как
    /// direction × along + perpendicular × perpOffset; сам perpOffset берётся по середине отрезка, у
    /// почти параллельных осей концы дают разное смещение.</summary>
    public static (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(
        TopologyPoint frameDirection,
        TopologyPoint framePerpendicular,
        TopologyPoint itemDirection,
        TopologyPoint itemPerpendicular,
        double itemAlongMin,
        double itemAlongMax,
        double itemPerpOffset)
    {
        TopologyPoint offset = itemPerpendicular * itemPerpOffset;
        TopologyPoint start = (itemDirection * itemAlongMin) + offset;
        TopologyPoint end = (itemDirection * itemAlongMax) + offset;

        double alongStart = start.Dot(frameDirection);
        double alongEnd = end.Dot(frameDirection);
        double perpOffset = (start + end).Dot(framePerpendicular) / 2.0;

        return alongStart <= alongEnd
            ? (alongStart, alongEnd, perpOffset)
            : (alongEnd, alongStart, perpOffset);
    }

    /// <summary>
    /// Средневзвешенный по длине perp-offset группы: Σ perp·len / Σ len, вес каждого члена не менее 1e-9.
    /// Середина между min/max смещением группы игнорирует, сколько на каждом из них материала — один
    /// короткий выброс на границе допуска утаскивал всю объединённую линию на половину порога от
    /// реальной стены. Общая реализация для RoomLineMerger и WallContourSegmentMerger.EmitLayer —
    /// раньше каждый считал это по-своему.
    /// </summary>
    public static double WeightedPerpOffset(IEnumerable<(double PerpOffset, double Length)> members)
    {
        double weightedSum = 0;
        double totalWeight = 0;

        foreach ((double perpOffset, double length) in members)
        {
            double weight = Math.Max(length, 1e-9);
            weightedSum += perpOffset * weight;
            totalWeight += weight;
        }

        return weightedSum / totalWeight;
    }

    /// <summary>
    /// Отрезки связаны вдоль оси: перекрытие проекций либо зазор ≤ gapThreshold.
    /// Каноническая реализация, эквивалентная прежним инлайн-проверкам обоих merger'ов.
    /// </summary>
    public static bool AlongConnected(double alongMinA, double alongMaxA, double alongMinB, double alongMaxB, double gapThreshold)
    {
        // A левее B: зазор между A и B
        if (alongMaxA < alongMinB)
        {
            return alongMinB - alongMaxA <= gapThreshold;
        }

        // не «A левее B»: либо B перекрывает A, либо A правее B — тогда зазор с другой стороны
        return alongMaxB >= alongMinA || alongMinA - alongMaxB <= gapThreshold;
    }
}
