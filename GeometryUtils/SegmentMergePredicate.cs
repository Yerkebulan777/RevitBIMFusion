namespace GeometryUtils;

/// <summary>
/// Общие геометрические предикаты слияния коллинеарных / почти параллельных отрезков.
/// Единственное место трёх проверок, ранее дублированных в <c>WallContourSegmentMerger</c>
/// (GeometryUtils, контур периметра) и <c>ParallelLineMerger</c> (RevitUtils, merge линий помещений).
/// Каждая оболочка сохраняет свою стратегию группировки (якорная / транзитная) и тип вывода —
/// сюда вынесена только чистая геометрия.
/// </summary>
public static class SegmentMergePredicate
{
    /// <summary>
    /// Параллельность осей по угловому допуску: |sin угла между направлениями| &lt; <paramref name="parallelTolerance"/>.
    /// Направления должны быть нормализованы. Допуск передаёт вызывающий: контур ≈ exact (бакетирование),
    /// merge линий помещений — sin 5° (как <c>VectorHelper.IsParallel</c>).
    /// </summary>
    public static bool AreParallel(TopologyPoint directionA, TopologyPoint directionB, double parallelTolerance) =>
        Math.Abs(directionA.Cross(directionB)) < parallelTolerance;

    /// <summary>
    /// Поперечное смещение в пределах порога: |Δperp| ≤ <paramref name="perpThreshold"/>.
    /// </summary>
    public static bool WithinPerpGap(double perpOffsetA, double perpOffsetB, double perpThreshold) =>
        Math.Abs(perpOffsetA - perpOffsetB) <= perpThreshold;

    /// <summary>
    /// Отрезки связаны вдоль оси: перекрытие проекций либо зазор ≤ <paramref name="gapThreshold"/>.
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
